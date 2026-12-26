using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using QuestPatcher.Axml;
using QuestPatcher.Core.Models;
using QuestPatcher.Core.Patching;
using QuestPatcher.Core.Utils;
using QuestPatcher.Zip;
using Serilog;

namespace QuestPatcher.Core
{
    /// <summary>
    /// Manages the current installation of the app.
    /// </summary>
    public class InstallManager : INotifyPropertyChanged
    {
        public const string JsonTagName = "modded.json";

        public static readonly IReadOnlyList<string> QuestLoaderTagNames = new List<string>
        {
            "BMBF.modded", // Legacy BMBF
            "modded", // Legacy QuestPatcher
        };
        public const string ManifestPath = "AndroidManifest.xml";

        public static readonly JsonSerializerOptions TagSerializerOptions = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private const string DataDirectoryTemplate = "/sdcard/Android/data/{0}/files";
        private const string ObbDirectoryTemplate = "/sdcard/Android/obb/{0}";
        private const string DataBackupTemplate = "/sdcard/QuestPatcher/{0}/backup";
        private const string ObbBackupTemplate = "/sdcard/QuestPatcher/{0}/obb";
        private const string SaveDataBackupTemplate = "/sdcard/QuestPatcher/{0}/SaveData";
        private const string DatakeeperTemplate = "/sdcard/ModData/{0}/Mods/datakeeper";

        /// <summary>
        /// The APK currently installed on the quest
        /// </summary>
        public ApkInfo? InstalledApp { get => _installedApp; private set { if (_installedApp != value) { _installedApp = value; NotifyPropertyChanged(); } } }
        private ApkInfo? _installedApp;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// The /sdcard/Android/data/... directory for the installed app
        /// </summary>
        private string DataPath => string.Format(DataDirectoryTemplate, _config.AppId);

        /// <summary>
        /// The /sdcard/Android/obb/... directory for the installed app
        /// </summary>
        private string ObbPath => string.Format(ObbDirectoryTemplate, _config.AppId);

        private readonly string _currentlyInstalledPath;
        private readonly AndroidDebugBridge _debugBridge;
        private readonly Config _config;
        private readonly IUserPrompter _prompter;
        private readonly Action _quit;

        public InstallManager(SpecialFolders specialFolders, AndroidDebugBridge debugBridge, Config config,
            IUserPrompter prompter, Action quit)
        {
            _currentlyInstalledPath = Path.Combine(specialFolders.PatchingFolder, "currentlyInstalled.apk");
            _debugBridge = debugBridge;
            _config = config;
            _prompter = prompter;
            _quit = quit;
        }

        /// <summary>
        /// Checks for tag files to find out which modloader an APK contains, if any.
        /// </summary>
        /// <param name="apk">The APK to check for modloaders</param>
        /// <returns>The modloader detected, if any</returns>
        private static async Task<ModLoader?> GetModLoader(ApkZip apk)
        {
            // If APK is patched with a legacy questloader tag
            if (QuestLoaderTagNames.Any(tag => apk.ContainsFile(tag)))
            {
                Log.Information("Legacy tag indicates APK is modded with QuestLoader");
                return ModLoader.QuestLoader;
            }

            // Otherwise, we will check for the modern "modded.json" tag
            if (apk.ContainsFile(JsonTagName))
            {
                ModdedTag? tag;
                try
                {
                    using var jsonStream = await apk.OpenReaderAsync(JsonTagName);
                    tag = await JsonSerializer.DeserializeAsync<ModdedTag>(jsonStream, TagSerializerOptions);
                }
                catch (JsonException ex)
                {
                    Log.Warning(ex, "Failed to read the modded tag, the modloader is unknown");
                    return ModLoader.Unknown;
                }

                // A tag without a modloader name counts as an unknown modloader
                string? modloaderName = tag?.ModloaderName;
                if (string.Equals(modloaderName, "QuestLoader", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Information("APK is modded with QuestLoader");
                    return ModLoader.QuestLoader;
                }
                else if (string.Equals(modloaderName, "Scotland2", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Information("APK is modded with Scotland2");
                    return ModLoader.Scotland2;
                }
                else
                {
                    Log.Warning("Unknown modloader found in APK: {ModloaderName}", modloaderName);
                    return ModLoader.Unknown;
                }
            }

            Log.Information("APK is not modded");
            return null;
        }

        /// <summary>
        /// Finds the version of an APK, as specified in its manifest.
        /// </summary>
        /// <param name="apk">The APK to find the version of</param>
        /// <returns>The version of the APK</returns>
        private static async Task<string> GetApkVersion(ApkZip apk)
        {
            var manifest = await LoadManifest(apk);
            return (string) manifest.Attributes.Single(attr => attr.Name == "versionName").Value;
        }

        /// <summary>
        /// Finds the package ID of an APK, as specified in its manifest.
        /// </summary>
        /// <param name="apkPath">The path of the APK</param>
        /// <returns>The package ID of the APK</returns>
        public static async Task<string> GetPackageId(string apkPath)
        {
            await using var apkStream = File.OpenRead(apkPath);
            await using var apk = await ApkZip.OpenAsync(apkStream);

            var manifest = await LoadManifest(apk);
            return (string) manifest.Attributes.Single(attr => attr.Name == "package").Value;
        }

        private static async Task<AxmlElement> LoadManifest(ApkZip apk)
        {
            // Need a seekable stream to load AXML
            using var memStream = new MemoryStream();
            using var manifestStream = await apk.OpenReaderAsync(ManifestPath);
            await manifestStream.CopyToAsync(memStream);
            memStream.Position = 0;

            return AxmlLoader.LoadDocument(memStream);
        }


        /// <summary>
        /// Loads the currently installed APK from the Quest, and checks if it is patched.
        /// </summary>
        /// <exception cref="PatchingException">If the APK contained no 32-bit or 64-bit il2cpp.so, and so is not valid for use by QuestPatcher</exception>
        /// <exception cref="GameIsCrackedException">If a cracked game is detected</exception>
        public async Task LoadInstalledApp()
        {
            Log.Information("Downloading APK from the Quest . . .");
            await _debugBridge.DownloadApk(_config.AppId, _currentlyInstalledPath);

            await CheckModdingStatus();
        }

        private async Task CheckModdingStatus()
        {
            Log.Information("Checking APK modding status");
            var app = await LoadApkInfo(_currentlyInstalledPath);
            Log.Information("APK is {Bit} bit", app.Is64Bit ? "64" : "32");
            if (!app.IsModded && app.SemVersion != null)
            {
                // Change the mod loader in patching options to the correct one for the version of beat saber
                _config.PatchingOptions.ModLoader = BeatSaberUtils.GetDefaultModLoader(app.SemVersion);
            }

            InstalledApp = app;
        }

        internal static async Task<ApkInfo> LoadApkInfo(string apkPath)
        {
            await using var apkStream = File.OpenRead(apkPath);
            await using var apk = await ApkZip.OpenAsync(apkStream);

            if (apk.ContainsFile("lib/arm64-v8a/libfrda.so") || apk.ContainsFile("lib/arm64-v8a/libscript.so"))
            {
                Log.Warning("Game is cracked!");
                throw new GameIsCrackedException("Game is cracked!");
            }

            var modloader = await GetModLoader(apk);
            string version = await GetApkVersion(apk);

            bool is64Bit = apk.ContainsFile("lib/arm64-v8a/libil2cpp.so");
            bool is32Bit = apk.ContainsFile("lib/armeabi-v7a/libil2cpp.so");

            if (!is64Bit && !is32Bit)
            {
                throw new PatchingException("The loaded APK did not contain a 32 or 64 bit libil2cpp for patching. This either means that it is of an unsupported architecture, or it is not an il2cpp unity app."
                    + " Please complain to Laurie if you're annoyed that QuestPatcher doesn't support unreal.");
            }

            return new ApkInfo(version, modloader, is64Bit, apkPath);
        }

        /// <summary>
        /// Removes the downloaded APK and sets the installed APK to null.
        /// </summary>
        public void ResetInstalledApp()
        {
            if (File.Exists(_currentlyInstalledPath))
            {
                File.Delete(_currentlyInstalledPath);
            }
            InstalledApp = null;
        }


        /// <summary>
        /// Called to notify that the installed APK has changed.
        /// </summary>
        /// <param name="newApk">The path to the apk that was just installed. Will be moved upon calling</param>
        /// <exception cref="PatchingException">If the APK contained no 32-bit or 64-bit il2cpp.so, and so is not valid for use by QuestPatcher</exception>
        public async Task NewApkInstalled(string newApk)
        {
            if (File.Exists(_currentlyInstalledPath))
            {
                File.Delete(_currentlyInstalledPath);
            }

            File.Move(newApk, _currentlyInstalledPath);
            await CheckModdingStatus(); // Update the information about the app currently installed
        }

        /// <summary>
        /// Creates a backup of the /sdcard/Android/data/... directory for the current app.
        /// </summary>
        /// <remarks>
        /// The backup isn't restored after installing. The restored files would belong to adb's shell user,
        /// and datakeeper, which restores its own copies whenever the game starts, crashes the game when it can't replace them.
        /// </remarks>
        /// <exception cref="PatchingException">When the save data couldn't be backed up</exception>
        private async Task CreateDataBackup()
        {
            string backupPath = string.Format(DataBackupTemplate, _config.AppId);

            // Check if the data directory exists and skip if it doesn't.
            if (!await _debugBridge.Exists(DataPath))
            {
                return;
            }

            // Remove the backup path if it already exists and then recreate it
            await _debugBridge.RemoveDirectory(backupPath);
            await _debugBridge.CreateDirectory(backupPath);

            var saveDataNames = (await _debugBridge.ListDirectoryFiles(DataPath, true))
                .Where(name => name.EndsWith(".dat"))
                .ToList();

            // Let datakeeper restore the save data if it hasn't backed it up yet.
            // This is the only way the save data comes back after installing, e.g. when modding the game for the first time.
            try
            {
                var datakeeperPath = string.Format(DatakeeperTemplate, _config.AppId);
                foreach (var name in saveDataNames)
                {
                    var datakeeperFile = Path.Combine(datakeeperPath, name);
                    if (await _debugBridge.Exists(datakeeperFile)) continue;

                    await _debugBridge.CreateDirectory(datakeeperPath);
                    await _debugBridge.CopyFile(Path.Combine(DataPath, name), datakeeperFile);
                }
            }
            catch (AdbException ex)
            {
                throw new PatchingException("Failed to copy the save data for datakeeper", ex);
            }

            // Copy the save data outside the data directory as an extra backup.
            // Old copies are removed first, so a failed copy doesn't leave a mix of old and new copies.
            if (saveDataNames.Count > 0)
            {
                var saveDataBackupPath = string.Format(SaveDataBackupTemplate, _config.AppId);
                try
                {
                    await _debugBridge.RemoveDirectory(saveDataBackupPath);
                    await _debugBridge.CreateDirectory(saveDataBackupPath);
                    await _debugBridge.CopyFiles(PairFiles(saveDataNames, DataPath, saveDataBackupPath));
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to make the extra copy of the save data");
                    try
                    {
                        // Otherwise the user would be pointed to an incomplete copy
                        await _debugBridge.RemoveDirectory(saveDataBackupPath);
                    }
                    catch (Exception removeEx)
                    {
                        Log.Warning(removeEx, "Failed to remove the incomplete copy of the save data");
                    }
                }
            }

            try
            {
                // Copied rather than moved, so the data is untouched until the original app is uninstalled
                await CopyDataDirectory(DataPath, Path.Combine(backupPath, "files"), saveDataNames);
            }
            catch (AdbException ex)
            {
                throw new PatchingException("Failed to back up the save data", ex);
            }
        }

        /// <summary>
        /// Creates a backup of the /sdcard/Android/obb/... directory for the current app.
        /// </summary>
        /// <returns>The path to the backup on the quest, or null if the app has no obb directory</returns>
        private async Task<string?> CreateObbBackup()
        {
            string backupPath = string.Format(ObbBackupTemplate, _config.AppId);

            // Check if the obb directory exists and skip if it doesn't.
            if (!await _debugBridge.Exists(ObbPath))
            {
                return null;
            }

            // Remove the backup path if it already exists
            await _debugBridge.RemoveDirectory(backupPath);
            // Copied rather than moved, so the obb files are untouched until the original app is uninstalled
            await _debugBridge.CopyDirectory(ObbPath, backupPath);

            return backupPath;
        }
        /// <summary>
        /// Copies a data directory, only failing if the save data in it couldn't be copied.
        /// </summary>
        /// <param name="saveDataNames">The names of the save data files in <paramref name="from"/></param>
        private async Task CopyDataDirectory(string from, string to, List<string> saveDataNames)
        {
            try
            {
                await _debugBridge.CopyDirectory(from, to);
            }
            catch (AdbException ex)
            {
                // Some of the game's own caches can't be copied, which doesn't matter as long as the save data is
                Log.Warning(ex, "Some files couldn't be copied");
            }

            // Copied again, so an error means the save data itself couldn't be copied
            await _debugBridge.CopyFiles(PairFiles(saveDataNames, from, to));
        }

        private static List<KeyValuePair<string, string>> PairFiles(IEnumerable<string> names, string fromDirectory, string toDirectory)
        {
            return names.Select(name => new KeyValuePair<string, string>(Path.Combine(fromDirectory, name), Path.Combine(toDirectory, name))).ToList();
        }

        /// <summary>
        /// Restores a obb backup created with CreateObbBackup.
        /// </summary>
        /// <param name="backupPath">The path to the backup on the quest</param>
        private async Task RestoreObbBackup(string backupPath)
        {
            // Remove the obb directory if it already exists
            await _debugBridge.RemoveDirectory(ObbPath);
            // Copied rather than moved, so the backup stays complete until the restore has worked
            await _debugBridge.CopyDirectory(backupPath, ObbPath);
            // The copies belong to adb's shell user, so make sure the game can use them
            await _debugBridge.MakeWritableRecursively(ObbPath);
        }

        public async Task<string?> DownloadObbFile(string obbName, string destinationFolder)
        {
            string obbPath = Path.Combine(ObbPath, obbName);
            if (!await _debugBridge.Exists(obbPath))
            {
                return null;
            }

            string destinationPath = Path.Combine(destinationFolder, obbName);
            await _debugBridge.DownloadFile(obbPath, destinationPath);
            return destinationPath;
        }

        public async Task ReplaceObbFile(string oldObbName, string newObbName, string sourcePath)
        {
            string oldPath = Path.Combine(ObbPath, oldObbName);
            if (await _debugBridge.Exists(oldPath))
            {
                await _debugBridge.DeleteFile(oldPath);
            }

            string newPath = Path.Combine(ObbPath, newObbName);
            await _debugBridge.UploadFile(sourcePath, newPath);
        }

        /// <summary>
        /// Replaces the installed app with the given APK, keeping a backup of its data and its obb files.
        /// If the APK can't be installed, the original app is installed again.
        /// </summary>
        /// <param name="path">The path to the APK to install</param>
        /// <param name="obbPaths">Obb files that replace the current ones. If null, the current obb files are kept.</param>
        /// <param name="onUninstalled">Called after the original app is uninstalled, before the APK is installed</param>
        /// <exception cref="GameBrokenException">When the game is broken beyond repair</exception>
        public async Task ReplaceApp(string path, IReadOnlyCollection<string>? obbPaths = null, Action? onUninstalled = null)
        {
            string? originalApkPath = InstalledApp?.Path;
            await _debugBridge.ForceStop(_config.AppId);

            // The backups are copies, so the original app keeps all its files until it is uninstalled,
            // and nothing has to be restored if anything fails before that
            Log.Information("Backing up data directory");
            await CreateDataBackup();
            Log.Information("Backing up obb directory");
            string? obbBackupPath = await CreateObbBackup();

            try
            {
                Log.Information("Uninstalling the original APK");
                if (!await _debugBridge.UninstallApp(_config.AppId))
                {
                    Log.Warning("APK was already uninstalled");
                }
            }
            catch (Exception ex)
            {
                if (await IsAppInstalled() != false)
                {
                    Log.Error(ex, "Failed to uninstall the original APK");
                    throw;
                }

                // e.g. the connection dropped after the Quest had uninstalled it
                Log.Warning(ex, "Uninstalling the original APK reported an error, but it is uninstalled");
            }

            onUninstalled?.Invoke();
            try
            {
                Log.Information("Installing the new APK . . .");
                await _debugBridge.InstallApp(path);
                if (obbPaths != null)
                {
                    await PushObbFiles(obbPaths);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to install the new APK, reinstalling the original one");
                await ReinstallOriginalApp(originalApkPath, obbBackupPath, ex);
                throw;
            }

            // The data backup must not be restored, see CreateDataBackup
            if (obbBackupPath == null) return;

            if (obbPaths == null)
            {
                Log.Information("Restoring obb backup");
                await RestoreObbBackupOrGiveUp(obbBackupPath);
                return;
            }

            // The new obb files have replaced the old ones
            await DeleteObbBackup(obbBackupPath);
        }

        /// <summary>
        /// Uninstalls the broken app and tells the user to install it again. Quits if the user chooses to.
        /// </summary>
        /// <returns>The exception for the caller to throw</returns>
        internal async Task<GameBrokenException> GiveUpBrokenApp(string message, Exception cause)
        {
            Log.Error("The game is broken beyond repair, uninstalling it");
            bool uninstalled;
            try
            {
                await _debugBridge.UninstallApp(_config.AppId);
                uninstalled = true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to uninstall the broken game");
                uninstalled = await IsAppInstalled() == false;
            }

            if (await _prompter.PromptGameBroken(uninstalled, await FindSaveDataBackup(), cause))
            {
                _quit();
            }

            return new GameBrokenException(message, cause);
        }

        /// <returns>Whether the app is installed, or null if that can't be checked</returns>
        private async Task<bool?> IsAppInstalled()
        {
            try
            {
                return await _debugBridge.IsPackageInstalled(_config.AppId);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to check whether the game is installed");
                return null;
            }
        }

        /// <returns>The folder with the copy of the save data, or null if there is none</returns>
        private async Task<string?> FindSaveDataBackup()
        {
            string path = string.Format(SaveDataBackupTemplate, _config.AppId);
            try
            {
                return await _debugBridge.Exists(path) ? path : null;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to check for the save data backup");
                return null;
            }
        }

        private async Task ReinstallOriginalApp(string? originalApkPath, string? obbBackupPath, Exception installException)
        {
            if (originalApkPath == null)
            {
                Log.Error("No original APK to reinstall");
                throw await GiveUpBrokenApp("Failed to install the APK", installException);
            }

            try
            {
                // Remove whatever part of the new app did get installed
                await _debugBridge.UninstallApp(_config.AppId);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to uninstall the new APK, reinstalling the original one anyway");
            }

            try
            {
                await _debugBridge.InstallApp(originalApkPath);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to reinstall the original APK");
                // The install's error explains why the game had to be reinstalled
                throw await GiveUpBrokenApp("Failed to reinstall the original APK", new AggregateException(installException, ex));
            }

            // The data backup must not be restored, see CreateDataBackup
            if (obbBackupPath != null)
            {
                await RestoreObbBackupOrGiveUp(obbBackupPath);
            }
        }

        private async Task RestoreObbBackupOrGiveUp(string obbBackupPath)
        {
            try
            {
                await RestoreObbBackup(obbBackupPath);
            }
            catch (Exception ex)
            {
                // The game doesn't work without its obb files, and rolling back would need them as well
                Log.Error(ex, "Failed to restore obb backup");
                throw await GiveUpBrokenApp("Failed to restore the obb backup", ex);
            }

            await DeleteObbBackup(obbBackupPath);
        }

        private async Task DeleteObbBackup(string obbBackupPath)
        {
            try
            {
                await _debugBridge.RemoveDirectory(obbBackupPath);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to delete the obb backup");
            }
        }

        /// <summary>
        /// Uninstalls the current app
        /// </summary>
        /// <returns></returns>
        public async Task UninstallApp()
        {
            if(!await _debugBridge.UninstallApp(_config.AppId))
            {
                Log.Warning("APK was already uninstalled. QuestPatcher is (was) out of sync.");
            }
            InstalledApp = null;
            _quit();
        }

        /// <summary>
        /// Installs the given APK and obb files when no app is installed.
        /// </summary>
        /// <exception cref="GameBrokenException">When the APK was installed, but the obb files couldn't be</exception>
        public async Task InstallApp(string path, IReadOnlyCollection<string> obbPaths)
        {
            await _debugBridge.InstallApp(path);
            try
            {
                await PushObbFiles(obbPaths);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to push obb files");
                throw await GiveUpBrokenApp("Failed to push obb files", ex);
            }
        }

        private async Task PushObbFiles(IReadOnlyCollection<string> obbPaths)
        {
            await _debugBridge.CreateDirectory(ObbPath);
            foreach (string obbPath in obbPaths)
            {
                string obbPathOnQuest = Path.Combine(ObbPath, Path.GetFileName(obbPath));
                await _debugBridge.UploadFile(obbPath, obbPathOnQuest);
            }
        }

        private void NotifyPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

    }
}

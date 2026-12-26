using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using QuestPatcher.Core;
using QuestPatcher.Core.Modding;
using QuestPatcher.Core.Models;
using QuestPatcher.Core.Patching;
using QuestPatcher.Models;
using QuestPatcher.Resources;
using QuestPatcher.Services;
using ReactiveUI;
using Serilog;

namespace QuestPatcher.ViewModels
{
    public class GameInstallerViewModel : ViewModelBase
    {
        private readonly Config _config;
        private readonly Window _window;
        private readonly QuestPatcherUiService _uiService;
        private readonly OperationLocker _locker;
        private readonly InstallManager _installManager;
        private readonly ModManager _modManager;

        public enum InstallResult
        {
            Installed,
            Failed,
            Cancelled,
            GameBroken
        }

        private readonly TaskCompletionSource<InstallResult> _resultSource = new();

        private InstallResult _result = InstallResult.Cancelled;

        public bool IsVersionSwitching { get; }

        /// <summary>
        /// Completes with the result of installing when the window is closed.
        /// </summary>
        public Task<InstallResult> Result => _resultSource.Task;

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                _isLoading = value;
                this.RaisePropertyChanged();
            }
        }

        private string _apkPath = "";
        public string ApkPath
        {
            get => _apkPath;
            private set
            {
                _apkPath = value;
                this.RaisePropertyChanged();
            }
        }

        private IReadOnlyList<string> _obbPaths = new List<string>();
        public IReadOnlyList<string> ObbPaths {
            get => _obbPaths;
            private set
            {
                _obbPaths = value;
                this.RaisePropertyChanged();
                this.RaisePropertyChanged(nameof(ObbSelected));
            }
        }

        public bool ObbSelected => ObbPaths.Count > 0;

        public GameInstallerViewModel(bool isVersionSwitching, Config config, Window window, QuestPatcherUiService uiService, OperationLocker locker, InstallManager installManager, ModManager modManager)
        {
            IsVersionSwitching = isVersionSwitching;
            _config = config;
            _window = window;
            _uiService = uiService;
            _locker = locker;
            _installManager = installManager;
            _modManager = modManager;
            
            window.Closing += (sender, args) =>
            {
                if (IsLoading)
                {
                    args.Cancel = true;
                    return;
                }

                _resultSource.TrySetResult(_result);
            };
        }


        public async Task SelectApk()
        {
            var options = new FilePickerOpenOptions
            {
                AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("Beat Saber APK") { Patterns = new[] { "*.apk" } } }
            };
            var files = await _window.StorageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0)
            {
                ApkPath = "";
                return;
            }
            string file = files[0].Path.LocalPath;
            if (!await IsValidApk(file))
            {
                DialogBuilder builder1 = new()
                {
                    Title = Strings.GameInstaller_WrongFile_Title,
                    Text = string.Format(Strings.GameInstaller_WrongFile_Text, _config.AppId),
                    HideCancelButton = true
                };
                await builder1.OpenDialogue(_window);
                return;
            }
            ApkPath = file;
        }

        /// <returns>Whether the file is an APK of the app being modded</returns>
        private async Task<bool> IsValidApk(string path)
        {
            try
            {
                var packageId = await InstallManager.GetPackageId(path);
                if (packageId == _config.AppId) return true;

                Log.Warning("The selected APK is for another app: {PackageId}", packageId);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to read the selected APK");
            }

            return false;
        }

        public async Task SelectObb()
        {
            var options = new FilePickerOpenOptions
            {
                AllowMultiple = true, FileTypeFilter = new[] { new FilePickerFileType(Strings.GameInstaller_ObbFileType) { Patterns = new[] { "*.obb" } } }
            };
            var files = await _window.StorageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0)
            {
                ObbPaths = new List<string>();
                return;
            }

            ObbPaths = files.Select(file => file.Path.LocalPath).ToList();
        }

        public async Task InstallGame()
        {
            if (string.IsNullOrWhiteSpace(ApkPath)) return;
            
            var builder1 = new DialogBuilder
            {
                Title = Strings.InstallApk_Starting_Title,
                Text = Strings.InstallApk_Starting_Text,
            };
            if (!await builder1.OpenDialogue(_window)) return;
            
            Log.Debug("Installing game with {ApkPath} and {ObbCount} obb files", ApkPath, ObbPaths.Count);
            _locker.StartOperation();
            IsLoading = true;
            try
            {
                if (IsVersionSwitching)
                {
                    await _installManager.ReplaceApp(ApkPath, ObbPaths);
                    try
                    {
                        await _modManager.DeleteAllMods();
                    }
                    catch (Exception e)
                    {
                        // The new version is installed, so the switch didn't fail
                        Log.Error(e, "Failed to delete the mods of the previous version");
                    }
                }
                else
                {
                    await _installManager.InstallApp(ApkPath, ObbPaths);
                }

                _result = InstallResult.Installed;
                // close the window after we're done, caller will handle success prompt
            }
            catch (GameBrokenException e)
            {
                // The user has already been told
                Log.Error(e, "Installing left the game broken");
                _result = InstallResult.GameBroken;
            }
            catch (Exception e)
            {
                Log.Error(e, "Install game failed with exception: {Exception}", e.Message);
                _result = InstallResult.Failed;
                var dialog = new DialogBuilder
                {
                    Title = Strings.Generic_Error,
                    Text = IsVersionSwitching ? Strings.GameInstaller_SwitchFailed_Text : Strings.GameInstaller_InstallFailed_Text,
                    HideCancelButton = true
                };
                
                dialog.WithException(e);
                await dialog.OpenDialogue(_window);
            }
            finally
            {
                _locker.FinishOperation();
                IsLoading = false;
                _window.Close();
            }
        }
    }
}

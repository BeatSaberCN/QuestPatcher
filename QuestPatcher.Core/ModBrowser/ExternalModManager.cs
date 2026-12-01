using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuestPatcher.Core.ModBrowser.Models;
using QuestPatcher.Core.Modding;
using QuestPatcher.Core.Models;
using QuestPatcher.Core.Utils;
using Serilog;

namespace QuestPatcher.Core.ModBrowser
{
    public class ExternalModManager
    {
        private const string BsqModsUrl = "https://mods.bsquest.xyz/";
        private const string BsqModsCnUrl = "https://qmods.bsaber.cn/";

        private string VersionModUrlBase => _config.ExternalModSource switch
        {
            ExternalModSource.Default => _getDefaultModSource() == ExternalModSource.BSQModsCN ? BsqModsCnUrl : BsqModsUrl,
            ExternalModSource.BSQMods => BsqModsUrl,
            ExternalModSource.BSQModsCN => BsqModsCnUrl,
            _ => BsqModsUrl
        };

        public event Action? ExternalModSourceChanged;

        private readonly Config _config;
        private readonly ExternalFilesDownloader _filesDownloader;
        private readonly InstallManager _installManager;
        private readonly ModManager _modManager;

        private readonly HttpClient _httpClient = WebUtils.HttpClient;
        // url -> mods, cache keyed by full url
        private readonly Dictionary<string, List<ExternalMod>> _modCache = new Dictionary<string, List<ExternalMod>>();

        private readonly Func<ExternalModSource> _getDefaultModSource;

        /// <param name="getDefaultModSource">Gets the source used when <see cref="Config.ExternalModSource"/> is <see cref="ExternalModSource.Default"/>.
        /// Only called when mods are fetched, not during construction.</param>
        public ExternalModManager(Config config, ExternalFilesDownloader filesDownloader, InstallManager installManager,
            ModManager modManager, Func<ExternalModSource> getDefaultModSource)
        {
            _config = config;
            _filesDownloader = filesDownloader;
            _installManager = installManager;
            _modManager = modManager;
            _getDefaultModSource = getDefaultModSource;

            _config.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(_config.ExternalModSource))
                {
                    var action = ExternalModSourceChanged;
                    action?.Invoke();
                }
            };
        }

        /// <summary>
        /// Gets the available mods for the specified game version
        /// </summary>
        /// <param name="gameVersion">The specific game version</param>
        /// <param name="cToken">Cancels the request</param>
        /// <returns>The mods available for the game version or null if http request failed</returns>
        /// <exception cref="OperationCanceledException">The request was cancelled through <paramref name="cToken"/></exception>
        /// <exception cref="Exception">Unexpected exception (not http) when loading mods</exception>
        public async Task<IReadOnlyList<ExternalMod>?> GetAvailableMods(string gameVersion, CancellationToken cToken = default)
        {
            var url = $"{VersionModUrlBase}{gameVersion}.json";
            Log.Debug("Fetching mods for {GameVersion} from {Url}", gameVersion, url);
            if (_modCache.TryGetValue(url, out var mods))
            {
                return mods;
            }

            mods = null;

            try
            {
                // id -> version -> mod
                var modsRaw =
                    await _httpClient.GetFromJsonAsync<Dictionary<string, Dictionary<string, JsonElement>>>(url, cToken);
                mods = new List<ExternalMod>(modsRaw!.Count);
                foreach (var (id, versions) in modsRaw)
                {
                    // Deserialize entries one by one, so one invalid entry doesn't break the whole thing
                    var latestMod = versions
                        .Select(pair => ParseExternalMod(id, pair.Key, pair.Value))
                        .OfType<ExternalMod>()
                        .MaxBy(mod => mod.Version);
                    if (latestMod != null)
                    {
                        mods.Add(latestMod);
                    }
                }
                Log.Debug("Loaded {ModCount} available mods for {GameVersion}", mods.Count, gameVersion);
            }
            catch (OperationCanceledException) when (cToken.IsCancellationRequested)
            {
                // Cancelled by the caller, not a timeout
                throw;
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                // There are no mods for this version yet. Not cached, so can be re-fetched later
                Log.Information("No mods found for {GameVersion}", gameVersion);
                return [];
            }
            catch (HttpRequestException e)
            {
                // something went wrong with the request
                if (e.StatusCode != null)
                {
                    Log.Warning("Fail to fetch mods, status code: {StatusCode}", e.StatusCode);
                }
                else
                {
                    Log.Warning(e, "Failed to fetch mods: {Message}", e.Message);
                }
            }
            catch (TaskCanceledException e)
            {
                // HttpClient throws this when the request times out
                Log.Warning(e, "Timed out fetching mods: {Message}", e.Message);
            }
            catch (Exception e)
            {
                // Something unexpected happened
                Log.Error(e, "Failed to fetch mods for {GameVersion}: {Message}", gameVersion, e.Message);
                throw new Exception($"Failed to fetch mods for {gameVersion}", e);
            }

            if (mods != null)
            {
                _modCache[url] = mods;
            }

            return mods;
        }

        /// <summary>
        /// Deserialize an external mod.
        /// </summary>
        /// <returns>The deserialize external mod, or null if it is invalid</returns>
        private static ExternalMod? ParseExternalMod(string id, string version, JsonElement element)
        {
            try
            {
                var mod = element.Deserialize<ExternalMod>(JsonSerializerOptions.Web);
                if (mod is { Version: not null })
                {
                    return mod;
                }

                Log.Warning("Skipping external mod {Id}@{Version}: missing version", id, version);
            }
            catch (Exception e)
            {
                Log.Warning(e, "Failed to deserialize external mod {Id}@{Version}: {Message}", id, version, e.Message);
            }

            return null;
        }

        /// <summary>
        /// Install the specified mod
        /// </summary>
        /// <param name="eMod">The mod to install</param>
        /// <exception cref="FileDownloadFailedException">Failed to download the mod file</exception>
        /// <returns>Whether install was successful</returns>
        public async Task<bool> InstallMod(ExternalMod eMod)
        {
            Log.Debug("Installing mod {Mod}", eMod.ToString());
            using var tempFile = new TempFile();
            await _filesDownloader.DownloadUri(eMod.DownloadUrl, tempFile.Path, eMod.Name);
            // assume the file is qmod since there isn't any other supported mod file type
            var qMod = await _modManager.TryParseMod(tempFile.Path, ".qmod");
            if (qMod is null)
            {
                return false;
            }

            if (qMod.ModLoader != _installManager.InstalledApp?.ModLoader)
            {
                Log.Warning("Trying to install an external mod with a different mod loader!");
                await _modManager.DeleteMod(qMod);
                throw new ModLoaderMismatchException(qMod.Id, qMod.ModLoader, _installManager.InstalledApp?.ModLoader);
            }

            await qMod.Install();
            await _modManager.SaveMods();
            return true;
        }
    }
}

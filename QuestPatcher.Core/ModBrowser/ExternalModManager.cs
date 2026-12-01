using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using QuestPatcher.Core.ModBrowser.Models;
using QuestPatcher.Core.Modding;
using QuestPatcher.Core.Models;
using Serilog;

namespace QuestPatcher.Core.ModBrowser
{
    public class ExternalModManager : IDisposable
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

        public event Action? ExternalModsLoaded;

        private readonly Config _config;
        private readonly ExternalFilesDownloader _filesDownloader;
        private readonly InstallManager _installManager;
        private readonly ModManager _modManager;

        private CancellationTokenSource? _preloadCts;

        // url -> loader, cache keyed by full url
        private readonly Dictionary<string, ExternalModLoader> _loaders = [];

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

            _installManager.PropertyChanged += (_, args) =>
            {
                if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(InstallManager.InstalledApp))
                {
                    PreLoadAvailableMods();
                }
            };

            _config.PropertyChanged += (_, args) =>
            {
                if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(Config.ExternalModSource))
                {
                    PreLoadAvailableMods();
                }
            };
        }

        public void Dispose()
        {
            _preloadCts?.Cancel();
            _preloadCts?.Dispose();
            _preloadCts = null;

            foreach (var loader in _loaders.Values)
            {
                loader.Dispose();
            }

            _loaders.Clear();
        }

        private void PreLoadAvailableMods()
        {
            _preloadCts?.Cancel();
            _preloadCts?.Dispose();
            _preloadCts = null;
            var gameVersion = _installManager.InstalledApp?.Version;
            if (gameVersion != null)
            {
                Log.Debug("Preloading available mods for {GameVersion}", gameVersion);
                var cts = new CancellationTokenSource();
                _preloadCts = cts;
                _ = LoadAvailableMods(gameVersion, cts.Token);
            }
        }

        private async Task<IDictionary<string, IDictionary<string, ExternalMod>>> LoadAvailableMods(string gameVersion,
            CancellationToken cToken = default)
        {
            var url = $"{VersionModUrlBase}{gameVersion}.json";
            if (!_loaders.TryGetValue(url, out var loader))
            {
                Log.Debug("Fetching mods for {GameVersion} from {Url}", gameVersion, VersionModUrlBase);
                loader = new ExternalModLoader(url);
                _loaders[url] = loader;
            }

            var mods = loader.Mods;
            if (mods != null)
            {
                Log.Debug("Using cached mods for {GameVersion} from {Url}", gameVersion, VersionModUrlBase);
            }
            else
            {
                mods = await loader.GetAvailableMods(cToken).ConfigureAwait(true);
            }

            var action = ExternalModsLoaded;
            action?.Invoke();
            return mods;
        }

        public bool TryGetAllMods(string gameVersion, out IDictionary<string, IDictionary<string, ExternalMod>>? mods)
        {
            var url = $"{VersionModUrlBase}{gameVersion}.json";
            if (!_loaders.TryGetValue(url, out var loader))
            {
                mods = null;
                return false;
            }

            mods = loader.Mods;
            return mods != null;
        }

        /// <summary>
        /// Gets the available mods for the specified game version
        /// </summary>
        /// <param name="gameVersion">The specific game version</param>
        /// <param name="cToken">Stops waiting for the request. The actual request will continue for caching purposes</param>
        /// <returns>The mods available for the game version or null if http request failed</returns>
        /// <exception cref="OperationCanceledException">The request was cancelled through <paramref name="cToken"/></exception>
        /// <exception cref="Exception">Unexpected exception (not http) when loading mods</exception>
        public async Task<IReadOnlyList<ExternalMod>?> GetAvailableMods(string gameVersion, CancellationToken cToken)
        {
            try
            {
                // id -> version -> mod
                var mods = await LoadAvailableMods(gameVersion, cToken);
                var latests = new List<ExternalMod>(mods.Count);
                foreach (var (id, versions) in mods)
                {
                    var latestMod = versions.Values.MaxBy(mod => mod.Version);
                    Debug.Assert(latestMod != null, $"No valid versions found for mod {id}");
                    latests.Add(latestMod);
                }

                return latests;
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

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using QuestPatcher.Core;
using QuestPatcher.Core.ModBrowser;
using QuestPatcher.Core.ModBrowser.Models;
using QuestPatcher.Core.Modding;
using QuestPatcher.Core.Models;
using QuestPatcher.Models;
using QuestPatcher.Resources;
using ReactiveUI;
using Serilog;

namespace QuestPatcher.ViewModels.ModBrowser
{
    public class BrowseModViewModel : ViewModelBase
    {
        public enum ModListState
        {
            Loading,
            Empty,
            ModsLoaded,
            LoadError
        }

        private readonly Window _window;
        private readonly Config _config;
        private readonly InstallManager _installManager;
        private readonly ModManager _modManager;
        private readonly ExternalModManager _externalModManager;
        private readonly CoreModsChecker _coreModsChecker;

        private readonly Dictionary<string, ExternalModViewModel> _modDictionary = [];
        public IReadOnlyList<ExternalModViewModel> Mods => _modDictionary.Values.OrderBy(mod => mod.Mod.Name).ToList();

        public OperationLocker Locker { get; }
        public ProgressViewModel ProgressView { get; }

        // do this so that the UI can bind to the state without using a long converter as below
        // Converter={x:Static ObjectConverters.Equal}, ConverterParameter={x:Static modBrowserVMs:ModListState.ModsLoaded}
        public bool IsModLoading => State == ModListState.Loading;
        public bool IsModListEmpty => State == ModListState.Empty;
        public bool IsModListLoaded => State == ModListState.ModsLoaded;
        public bool IsModLoadError => State == ModListState.LoadError;

        private HashSet<string> _selectedMods = new HashSet<string>();

        public bool IsAnyModSelected => _selectedMods.Count > 0;

        private string? _currentGameVersion = null;

        private CancellationTokenSource? _loadCts;

        public ModListState State
        {
            get;
            private set
            {
                field = value;
                this.RaisePropertyChanged();
                this.RaisePropertyChanged(nameof(IsModLoading));
                this.RaisePropertyChanged(nameof(IsModListEmpty));
                this.RaisePropertyChanged(nameof(IsModListLoaded));
                this.RaisePropertyChanged(nameof(IsModLoadError));
            }
        } = ModListState.Empty;

        public string EmptyMessage { get; private set; } = "";

        public Exception? LoadError { get; private set; } = null;

        public bool ShowBatchInstall
        {
            get;
            set
            {
                field = value;
                this.RaisePropertyChanged();
                if (!value)
                {
                    // uncheck all the mods when disable batch selection
                    foreach (var mod in Mods)
                    {
                        mod.IsChecked = false;
                    }
                }
            }
        }

        public string SelectedModsCountText => _selectedMods.Count == 0 ? "" : string.Format(Strings.BrowseMod_SelectedCount, _selectedMods.Count);

        // Mods with the latest version installed can't be selected, so they don't count
        public bool IsAllModsSelected
        {
            get => _selectedMods.Count == _modDictionary.Values.Count(mod => !mod.IsLatestInstalled);
            set
            {
                foreach (var mod in Mods)
                {
                    if (!value || !mod.IsLatestInstalled)
                    {
                        mod.IsChecked = value;
                    }
                }
            }
        }

        public BrowseModViewModel(Window window, Config config, OperationLocker locker, ProgressViewModel progressView, InstallManager installManager, ModManager modManager, ExternalModManager externalModManager, CoreModsChecker coreModsChecker)
        {
            _window = window;
            _config = config;
            Locker = locker;
            ProgressView = progressView;
            _installManager = installManager;
            _modManager = modManager;
            _externalModManager = externalModManager;
            _coreModsChecker = coreModsChecker;

            _installManager.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(InstallManager.InstalledApp))
                {
                    string? newVersion = _installManager.InstalledApp?.Version;
                    // no need to load again if the version is the same, it may because the app has just been patched
                    if (newVersion != _currentGameVersion)
                    {
                        _currentGameVersion = newVersion;
                        var __ = LoadMods();
                    }
                }
            };

            _config.PropertyChanged += (_, args) =>
            {
                if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(Config.ExternalModSource))
                {
                    var __ = LoadMods();
                }
            };
        }

        public async Task LoadMods()
        {
            var version = _currentGameVersion;
            if (string.IsNullOrWhiteSpace(version)) return;

            _loadCts?.Cancel();
            // previous cts will be disposed by the previous load
            var cts = new CancellationTokenSource();
            _loadCts = cts;
            var cToken = cts.Token;

            State = ModListState.Loading;
            UnsubscribeFromModInstallEvents();
            try
            {
                await Task.Delay(100, cToken); // Delay to prevent flickering
                foreach (var modVm in _modDictionary.Values)
                {
                    modVm.Dispose();
                }

                _modDictionary.Clear();
                _selectedMods.Clear();
                var mods = await _externalModManager.GetAvailableMods(version, cToken);
                cToken.ThrowIfCancellationRequested();
                if (mods == null)
                {
                    // network error
                    SetListState(ModListState.LoadError, Strings.BrowseMod_NetworkError);
                }
                else if (mods.Count == 0)
                {
                    SetListState(ModListState.Empty, string.Format(Strings.BrowseMod_NoMods, version));
                }
                else
                {
                    foreach (var mod in mods)
                    {
                        _modDictionary[mod.Id] = new ExternalModViewModel(mod, this);
                    }

                    SubscribeToModInstallEventsAndLoadInstallStatus();
                    SetListState(ModListState.ModsLoaded, "");
                }
            }
            catch (OperationCanceledException) when (cToken.IsCancellationRequested)
            {
                Log.Debug("External mod loading cancelled by a newer load");
                return;
            }
            catch (Exception e)
            {
                // unexpected error
                Log.Error("Unexpected error when loading mods: {Message}", e.Message);
                SetListState(ModListState.LoadError, Strings.BrowseMod_LoadError, e);
            }
            finally
            {
                if (_loadCts == cts)
                {
                    _loadCts = null;
                }
                cts.Dispose();

                this.RaisePropertyChanged(nameof(Mods));
                this.RaisePropertyChanged(nameof(IsAllModsSelected));
                this.RaisePropertyChanged(nameof(IsAnyModSelected));
                this.RaisePropertyChanged(nameof(SelectedModsCountText));
            }

            Debug.Assert(State != ModListState.Loading);
        }

        private void SetListState(ModListState state, string message, Exception? exception = null)
        {
            Log.Debug("Setting state to {State} ", state);
            State = state;
            EmptyMessage = message;
            LoadError = exception;
            this.RaisePropertyChanged(nameof(EmptyMessage));
            this.RaisePropertyChanged(nameof(LoadError));
        }

        private void SubscribeToModInstallEventsAndLoadInstallStatus()
        {
            _modManager.Mods.CollectionChanged -= OnModListChanged;
            _modManager.Mods.CollectionChanged += OnModListChanged;
            _modManager.Libraries.CollectionChanged -= OnModListChanged;
            _modManager.Libraries.CollectionChanged += OnModListChanged;

            AddInstallStatus(_modManager.Mods);
            AddInstallStatus(_modManager.Libraries);
        }

        private void UnsubscribeFromModInstallEvents()
        {
            _modManager.Mods.CollectionChanged -= OnModListChanged;
            _modManager.Libraries.CollectionChanged -= OnModListChanged;
        }

        private void OnModListChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                RemoveInstallStatus(_modDictionary.Keys);
                return;
            }

            if (args.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace)
            {
                AddInstallStatus(args.NewItems?.Cast<IMod>().ToArray());
            }

            if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace)
            {
                if (args.OldItems != null)
                {
                    RemoveInstallStatus(args.OldItems.Cast<IMod>().Select(mod => mod.Id).ToArray());
                }
            }
        }

        private void AddInstallStatus(ICollection<IMod>? mods)
        {
            if (mods == null) return;
            foreach (var mod in mods)
            {
                if (_modDictionary.TryGetValue(mod.Id, out var modVm))
                {
                    modVm.InstalledMod = mod;
                }
            }
        }

        private void RemoveInstallStatus(ICollection<string> mods)
        {
            foreach (string modId in mods)
            {
                if (_modDictionary.TryGetValue(modId, out var modVm))
                {
                    modVm.InstalledMod = null;
                }
            }
        }

        // Should only be called by ExternalModViewModel, since which mods can be selected depends on what is installed
        internal void OnModInstallStatusChanged()
        {
            this.RaisePropertyChanged(nameof(IsAllModsSelected));
        }

        // Should only be called by ExternalModViewModel to sync the select state
        internal void SetModSelection(string id, bool selected)
        {
            bool wasAllModsSelected = IsAllModsSelected;
            if (selected)
            {
                _selectedMods.Add(id);
                if (IsAllModsSelected)
                {
                    this.RaisePropertyChanged(nameof(IsAllModsSelected));
                }
            }
            else
            {
                _selectedMods.Remove(id);
                if (wasAllModsSelected)
                {
                    // it is definitely not all selected now
                    this.RaisePropertyChanged(nameof(IsAllModsSelected));
                }
            }

            this.RaisePropertyChanged(nameof(IsAnyModSelected));
            this.RaisePropertyChanged(nameof(SelectedModsCountText));
        }

        public async Task OnBatchInstallClicked()
        {
            if (_selectedMods.Count == 0) return;
            var selectedMods = Mods.Where(mod => mod is {IsChecked:true, IsLatestInstalled:false}).Select(mod => mod.Mod).ToList();
            if (await InstallSelectedMods(selectedMods))
            {
                ShowBatchInstall = false; //hide the batch install things after we successfully finished the batch install
            }
        }

        /// <summary>
        /// Install mods
        /// </summary>
        /// <param name="mods">Collection of mods to install</param>
        /// <returns>Whether all mods are successfully installed</returns>
        public async Task<bool> InstallSelectedMods(ICollection<ExternalMod> mods)
        {
            if (mods.Count == 0) return true;

            Locker.StartOperation();
            try
            {
                if (!await _coreModsChecker.EnsureCoreModsAsync()) return false;

                if (mods.Count == 1)
                {
                    return await InstallMod(mods.First(), true);
                }
                else
                {
                    foreach (var mod in mods)
                    {
                        // Install mod
                        if (_modDictionary.TryGetValue(mod.Id, out var modVm) && !modVm.IsLatestInstalled)
                        {
                            if (!await InstallMod(mod, false)) return false;
                        }
                    }
                    return true;
                }
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to install selected mods: {Message}", e.Message);
                var dialog = new DialogBuilder { Title = Strings.Generic_Error, Text = Strings.BrowseMod_InstallError, HideCancelButton = true };
                dialog.WithException(e);
                await dialog.OpenDialogue(_window);
                return false;
            }
            finally
            {
                Locker.FinishOperation();
            }
        }

        private async Task<bool> InstallMod(ExternalMod mod, bool isSingle)
        {
            Log.Debug("Installing {Mod}", mod.Name);
            try
            {
                if (await _externalModManager.InstallMod(mod))
                {
                    return true;
                }

                Log.Warning("Failed to install mod {Mod}", mod.Name);
                DialogBuilder dialog;
                if (isSingle)
                {
                    dialog = new DialogBuilder { Title = Strings.BrowseMod_InstallFailed_Title, Text = string.Format(Strings.BrowseMod_InstallFailed_Text, mod.Name) };
                }
                else
                {
                    dialog = new DialogBuilder
                    {
                        Title = Strings.BrowseMod_InstallFailed_Title, Text = string.Format(Strings.BrowseMod_InstallFailed_Continue_Text, mod.Name)
                    };
                    dialog.OkButton.Text = Strings.Generic_Continue;
                }

                return await dialog.OpenDialogue(_window);
            }
            catch (ModLoaderMismatchException e)
            {
                var dialog = new DialogBuilder
                {
                    Title = Strings.Mod_WrongModLoader_Title,
                    Text = string.Format(Strings.Mod_WrongModLoader_Text, e.ModLoader, e.InstalledModLoader),
                    HideCancelButton = true
                };
                await dialog.OpenDialogue(_window);
                return false;
            }
            catch (ModDowngradeException e)
            {
                var dialog = new DialogBuilder
                {
                    Title = Strings.Mod_InstallFailed,
                    Text = string.Format(Strings.Mod_Downgrade_Error, e.ModId, e.ExistingVersion, e.NewVersion),
                    HideCancelButton = true
                };
                await dialog.OpenDialogue(_window);
                return false;
            }
            catch (ModDependencyConflictException e)
            {
                var lines = e.Conflicts.Select(conflict => string.Format(Strings.Mod_DependencyConflict_Detail, conflict.DependantId, conflict.VersionRange, e.ModId, e.NewVersion));
                var dialog = new DialogBuilder
                {
                    Title = Strings.Mod_InstallFailed,
                    Text = string.Format(Strings.Mod_DependencyConflict_Error, e.ModId, e.NewVersion) + "\n" + string.Join("\n", lines),
                    HideCancelButton = true
                };
                await dialog.OpenDialogue(_window);
                return false;
            }
            catch (FileDownloadFailedException e)
            {
                Log.Error(e, "Failed to download files when installing mod {Mod}: {Message}", mod.Name, e.Message);
                var dialog = new DialogBuilder
                {
                    Title = Strings.Patching_FileDownloadFailed_Title,
                    Text = string.Format(Strings.BrowseMod_FileDownloadFailed_Text, mod.Name),
                    HideCancelButton = true
                };
                await dialog.OpenDialogue(_window);
                return false;
            }
        }
    }
}

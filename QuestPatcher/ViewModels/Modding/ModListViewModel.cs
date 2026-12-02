using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Avalonia.Controls;
using QuestPatcher.Core;
using QuestPatcher.Core.ModBrowser;
using QuestPatcher.Core.ModBrowser.Models;
using QuestPatcher.Core.Modding;
using QuestPatcher.Core.Utils;
using QuestPatcher.Models;
using QuestPatcher.Utils;
using ReactiveUI;
using Serilog;

namespace QuestPatcher.ViewModels.Modding
{
    public class ModListViewModel : ViewModelBase
    {
        public string Title { get; }

        public bool ShowBrowse { get; }

        public bool ShowDownloadLocalization
        {
            get => field && Util.IsUiSimplifiedChinese;
            private set
            {
                field = value;
                this.RaisePropertyChanged();
            }
        } = true;

        public OperationLocker Locker { get; }
        public ObservableCollection<ModViewModel> DisplayedMods { get; } = new();

        private readonly BrowseImportManager _browseManager;

        private readonly InstallManager _installManager;

        private readonly ExternalModManager _externalModManager;

        private readonly CoreModsChecker _coreModsChecker;

        private readonly Window _mainWindow;

        private IDictionary<string, IDictionary<string, ExternalMod>>? _externalMods;

        public ModListViewModel(string title, bool showBrowse, ObservableCollection<IMod> mods, ModManager modManager,
            InstallManager installManager, Window mainWindow, OperationLocker locker, BrowseImportManager browseManager,
            ExternalModManager externalModManager, CoreModsChecker coreModsChecker)
        {
            Title = title;
            ShowBrowse = showBrowse;
            Locker = locker;
            _browseManager = browseManager;
            _installManager = installManager;
            _externalModManager = externalModManager;
            _coreModsChecker = coreModsChecker;
            _mainWindow = mainWindow;

            externalModManager.ExternalModsLoaded += OnExternalModsLoaded;

            // There's probably a better way to create my ModViewModel for the mods in this ObservableCollection
            // If there if, please tell me/PR it.
            // I can't just use the mods directly because I want to add prompts for installing/uninstalling (e.g. incorrect game version)
            mods.CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Reset)
                {
                    DisplayedMods.Clear();
                    ShowDownloadLocalization = true;
                    return;
                }

                var newItemsContainsLocalization = false;
                if (args.NewItems != null)
                {
                    foreach (IMod mod in args.NewItems)
                    {
                        if (mod.Id == SharedConstants.LocalizationModId)
                        {
                            ShowDownloadLocalization = false;
                            newItemsContainsLocalization = true;
                        }

                        var vm = new ModViewModel(mod, modManager, installManager, mainWindow, locker);
                        DisplayedMods.Add(vm);
                        var externalMod = FindExternalMod(mod);
                        vm.ExternalMod = externalMod;
                    }
                }
                if (args.OldItems != null)
                {
                    foreach (IMod mod in args.OldItems)
                    {
                        if (!newItemsContainsLocalization && mod.Id == SharedConstants.LocalizationModId)
                        {
                            ShowDownloadLocalization = true;
                        }
                        DisplayedMods.Remove(DisplayedMods.Single(modView => modView.Mod == mod));
                    }
                }
            };
        }

        public async void OnBrowseClick()
        {
            await _browseManager.ShowModsBrowse();
        }

        public async void OnCheckCoreModsClick()
        {
            if (!Locker.IsFree) return;
            Locker.StartOperation();
            try
            {
                await _coreModsChecker.CheckCoreModsAsync();
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to check core mods");
            }
            finally
            {
                Locker.FinishOperation();
            }
        }

        public void OnDownloadLocalizationClick()
        {
            var version = _installManager.InstalledApp?.SemVersion;
            if (version is null || version < SharedConstants.LoqolizerSupportVersion)
            {
                Util.OpenWebpage("https://github.com/qe201020335/PolyglotInject/releases");
                return;
            }

            _ = new DialogBuilder
            {
                Title = "社区翻译",
                Text = "PolyglotInject 已被 Loqolizer 替代\n\n在 更多Mod 中安装 Loqolizer 即可获得社区翻译！",
                HideCancelButton = true
            }.OpenDialogue(_mainWindow);
        }

        private void OnExternalModsLoaded()
        {
            var version = _installManager.InstalledApp?.Version;
            if (string.IsNullOrEmpty(version)) return;

            _externalMods = _externalModManager.TryGetAllMods(version, out var mods) ? mods : null;
            if (_externalMods is not null)
            {
                Log.Debug("External mods loaded for {GameVersion}, updating mod list", version);
                foreach (var modView in DisplayedMods)
                {
                    var externalMod = FindExternalMod(modView.Mod);
                    modView.ExternalMod = externalMod;
                }
            }
        }

        private ExternalMod? FindExternalMod(IMod mod)
        {
            var external = _externalMods is not null &&
                           _externalMods.TryGetValue(mod.Id, out var versions) &&
                           versions.TryGetValue(mod.Version.ToString(), out var externalMod)
                ? externalMod
                : null;
            if (external is not null)
            {
                Log.Verbose("Found external mod for {ModId}: {ExternalMod}", mod.Id, external.Name);
            }
            else
            {
                Log.Debug("No external mod found for {ModId}@{ModVersion}", mod.Id, mod.Version);
            }

            return external;
        }
    }
}

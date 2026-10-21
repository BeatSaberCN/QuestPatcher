using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Avalonia.Controls;
using QuestPatcher.Core;
using QuestPatcher.Core.Modding;
using QuestPatcher.Core.Utils;
using QuestPatcher.Models;
using QuestPatcher.Resources;
using QuestPatcher.Utils;
using ReactiveUI;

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

        private readonly Window _mainWindow;

        public ModListViewModel(string title, bool showBrowse, ObservableCollection<IMod> mods, ModManager modManager, InstallManager installManager, Window mainWindow, OperationLocker locker, BrowseImportManager browseManager)
        {
            Title = title;
            ShowBrowse = showBrowse;
            Locker = locker;
            _browseManager = browseManager;
            _installManager = installManager;
            _mainWindow = mainWindow;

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
                        DisplayedMods.Add(new ModViewModel(mod, modManager, installManager, mainWindow, locker));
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
            await _browseManager.CheckCoreMods();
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
    }
}

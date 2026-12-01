using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using QuestPatcher.Core.ModBrowser.Models;
using QuestPatcher.Core.Modding;
using QuestPatcher.Resources;
using ReactiveUI;
using Serilog;

namespace QuestPatcher.ViewModels.ModBrowser
{
    public class ExternalModViewModel : ViewModelBase, IDisposable
    {
        public BrowseModViewModel Parent { get; }

        public ExternalMod Mod { get; }

        public bool IsChecked
        {
            get;
            set
            {
                field = value;
                this.RaisePropertyChanged();
                Parent.SetModSelection(Mod.Id, value);
            }
        }

        public IMod? InstalledMod
        {
            get;
            set
            {
                if (ReferenceEquals(field, value))
                {
                    return;
                }

                Log.Verbose("Updating install status for external mod {Mod}: {Status}", Mod.Name,
                    value?.Version.ToString() ?? "Not installed");
                if (field != null)
                {
                    field.PropertyChanged -= OnModPropertyChanged;
                }

                field = value;
                if (field != null)
                {
                    field.PropertyChanged -= OnModPropertyChanged;
                    field.PropertyChanged += OnModPropertyChanged;
                }

                this.RaisePropertyChanged();
                OnInstallStatusChanged();
            }
        }

        public string InstallButtonText => InstalledMod == null ? Strings.BrowseMod_Install :
            Mod.Version > InstalledMod.Version ? Strings.BrowseMod_Update : Strings.BrowseMod_Installed;

        public bool IsLatestInstalled => InstalledMod != null && Mod.Version <= InstalledMod.Version;

        public string InstalledVersionText => InstalledMod == null
            ? Strings.BrowseMod_NotInstalled
            : string.Format(Strings.BrowseMod_InstalledVersion, InstalledMod.Version);

        public ExternalModViewModel(ExternalMod mod, BrowseModViewModel parent)
        {
            Mod = mod;
            Parent = parent;
        }

        public void Dispose()
        {
            InstalledMod = null;
        }

        private void OnModPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (sender == InstalledMod && args.PropertyName == nameof(IMod.Version))
            {
                OnInstallStatusChanged();
            }
        }

        private void OnInstallStatusChanged()
        {
            this.RaisePropertyChanged(nameof(InstallButtonText));
            this.RaisePropertyChanged(nameof(IsLatestInstalled));
            this.RaisePropertyChanged(nameof(InstalledVersionText));

            // A mod with the latest version installed can't be selected
            if (IsLatestInstalled && IsChecked)
            {
                IsChecked = false;
            }

            Parent.OnModInstallStatusChanged();
        }

        public async Task InstallClicked()
        {
            await Parent.InstallSelectedMods(new List<ExternalMod> { Mod });
        }

        public void ViewClicked()
        {
            if (Parent.Locker.IsFree && !IsLatestInstalled && Parent.ShowBatchInstall)
            {
                IsChecked = !IsChecked;
            }
        }
    }
}

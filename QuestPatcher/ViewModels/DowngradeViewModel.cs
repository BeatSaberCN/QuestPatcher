using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using DynamicData;
using QuestPatcher.Core;
using QuestPatcher.Core.Downgrading;
using QuestPatcher.Core.Downgrading.Models;
using QuestPatcher.Core.Models;
using QuestPatcher.Core.Patching;
using QuestPatcher.Models;
using QuestPatcher.Resources;
using QuestPatcher.Services;
using ReactiveUI;
using Serilog;

namespace QuestPatcher.ViewModels
{
    public class DowngradeViewModel: ViewModelBase
    {
        private readonly Window _window;
        private readonly Window _mainWindow;
        private readonly Config _config;
        private readonly DowngradeManger _downgradeManger;
        private readonly InstallManager _installManager;
        private readonly OperationLocker _locker;
        private readonly QuestPatcherUiService _uiService;

        private bool _isLoading = true;

        public ObservableCollection<AppDiff> AvailablePaths { get; } = new();

        public AppDiff? SelectedPath { get; set; }

        public bool IsLoading
        {
            get => _isLoading;
            set
            {
                _isLoading = value;
                this.RaisePropertyChanged();
            }
        }

        public DowngradeViewModel(Window window, Window mainWindow, Config config, InstallManager installManager,
            DowngradeManger downgradeManger, OperationLocker locker, QuestPatcherUiService uiService)
        {
            _uiService = uiService;
            _window = window;
            _mainWindow = mainWindow;
            _config = config;
            _installManager = installManager;
            _downgradeManger = downgradeManger;
            _locker = locker;

            window.Opened += async (sender, args) => await LoadVersions(false);
            window.Closing += (sender, args) =>
            {
                if (IsLoading)
                {
                    args.Cancel = true;
                }
            };
        }

        public void Refresh()
        {
            if (!IsLoading)
            {
                _ = LoadVersions(true);
            }
        }

        private async Task LoadVersions(bool refresh)
        {
            IsLoading = true;
            Log.Debug("Loading available versions...");

            IReadOnlyList<AppDiff> paths;
            try
            {
                paths = await _downgradeManger.GetAvailablePathAsync(_installManager.InstalledApp?.Version, refresh);
                Log.Debug("Available paths: {Paths}", paths);
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to load available versions");
                IsLoading = false;
                var dialog = new DialogBuilder
                {
                    Title = Strings.Generic_Error,
                    Text = Strings.Downgrade_LoadFailed_Text,
                    HideCancelButton = true
                };
                dialog.WithException(e);
                _ = dialog.OpenDialogue(_mainWindow);
                _window.Close();
                return;
            }
            
            if (paths.Count == 0)
            {
                IsLoading = false;
                var dialog = new DialogBuilder
                {
                    Title = Strings.Downgrade_NotAvailable_Title,
                    Text = string.Format(Strings.Downgrade_NotAvailable_Text, _installManager.InstalledApp?.Version ?? "null"),
                    HideCancelButton = true
                };
                _ = dialog.OpenDialogue(_mainWindow);
                _window.Close();
                return;
            }

            AvailablePaths.Clear();
            AvailablePaths.AddRange(paths);

            SelectedPath = paths[0];
            this.RaisePropertyChanged(nameof(SelectedPath));
            
            IsLoading = false;
        }
        
        public async Task Downgrade()
        {
            Log.Debug("Selected version: {SelectedVersion}", SelectedPath);
            if (SelectedPath is null)
            {
                return;
            }

            if (_installManager.InstalledApp == null)
            {
                Log.Warning("Trying to downgrade without game being installed");
                return;
            }

            if (!_locker.IsFree) return;
            _locker.StartOperation();
            IsLoading = true;
            DialogBuilder? dialog = null;
            var gameBroken = false;
            try
            {
                bool result = await _downgradeManger.DowngradeApp(SelectedPath);
                if (result)
                {
                    dialog = new DialogBuilder { Title = Strings.Downgrade_Success_Title, Text = Strings.Downgrade_Success_Text, HideCancelButton = true };
                }
            }
            catch (GameBrokenException e)
            {
                // The user has already been told
                Log.Error(e, "Downgrading left the game broken");
                gameBroken = true;
            }
            catch (FileDownloadFailedException e)
            {
                Log.Error("Downgrade failed due to files could not be downloaded: {Message}", e.Message);

                dialog = new DialogBuilder
                {
                    Title = Strings.Patching_FileDownloadFailed_Title,
                    Text = Strings.Downgrade_FileDownloadFailed_Text,
                    HideCancelButton = true
                };
            }
            catch (Exception e)
            {
                Log.Error(e, "Downgrade failed with exception: {Exception}", e.Message);
                dialog = new DialogBuilder
                {
                    Title = Strings.Downgrade_Failed_Title,
                    Text = Strings.Generic_CheckLogs,
                    HideCancelButton = true
                };
                
                dialog.WithException(e);
            }
            finally
            {
                _locker.FinishOperation();
                IsLoading = false;
                if (dialog != null)
                {
                    _ = dialog.OpenDialogue(_mainWindow);
                    _window.Close();
                }
            }

            if (gameBroken)
            {
                _window.Close();
                await _uiService.Reload();
            }
        }
    }
}

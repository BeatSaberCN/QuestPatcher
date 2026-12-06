using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using QuestPatcher.Core;
using QuestPatcher.Resources;
using QuestPatcher.Utils;
using QuestPatcher.ViewModels;
using QuestPatcher.Views;

namespace QuestPatcher
{
    public class UIPrompter : IUserPrompter
    {
        private Window? _mainWindow;

        /// <summary>
        /// This exists instead of a constructor since the prompter must be immediately passed on QuestPatcherService's creation, so we initialise its members after the fact.
        /// Maybe there's a better workaround, but this works fine for now
        /// </summary>
        public void Init(Window mainWindow)
        {
            _mainWindow = mainWindow;
        }

        public async Task PromptUpdateAvailable(string latest)
        {
            var changes = SemanticVersioning.Version.TryParse(latest, out var latestVersion)
                ? await ChangelogLoader.TryLoadChanges(VersionUtil.QuestPatcherVersion, latestVersion)
                : null;

            DialogBuilder builder = new()
            {
                Title = Strings.Prompt_Update_Title,
                Text = string.Format(Strings.Prompt_Update_Text, VersionUtil.QuestPatcherVersion, latest),
                MarkdownText = changes,
                HideOkButton = true,
                HideCancelButton = true
            };
            builder.WithButtons(GetUpdateButtons());

            await builder.OpenDialogue(_mainWindow);
        }

        public async Task PromptUpdateCheckFailed(Exception? exception)
        {
            DialogBuilder builder = new()
            {
                Title = Strings.Prompt_UpdateCheckFailed_Title,
                Text = Strings.Prompt_UpdateCheckFailed_Text,
                HideCancelButton = true
            };
            builder.WithButtons(GetUpdateButtons());
            if (exception != null)
            {
                builder.WithException(exception);
            }

            await builder.OpenDialogue(_mainWindow);
        }

        private static List<ButtonInfo> GetUpdateButtons()
        {
            var buttons = new List<ButtonInfo>
            {
                new()
                {
                    Text = Strings.Prompt_Update_GitHub,
                    CloseDialogue = true,
                    ReturnValue = true,
                    OnClick = () => Util.OpenWebpage("https://github.com/BeatSaberCN/QuestPatcher/releases/latest")
                }
            };

            if (Util.IsUiSimplifiedChinese)
            {
                buttons.Add(new ButtonInfo
                {
                    Text = "进入网盘下载",
                    CloseDialogue = true,
                    ReturnValue = true,
                    OnClick = () => Util.OpenWebpage("https://bs.wgzeyu.com/drive/")
                });
                buttons.Add(new ButtonInfo
                {
                    Text = "进入QP教程",
                    CloseDialogue = true,
                    ReturnValue = true,
                    OnClick = () => Util.OpenWebpage("https://bs.wgzeyu.com/oq-guide-qp/#install_qp")
                });
            }

            return buttons;
        }

        public Task<bool> PromptAdbDisconnect(DisconnectionType type)
        {
            var builder = new DialogBuilder();
            builder.OkButton.Text = Strings.Generic_Retry;

            switch (type)
            {
                case DisconnectionType.NoDevice:
                    builder.Title = Strings.Prompt_AdbDisconnect_NoDevice_Title;
                    builder.Text = Strings.Prompt_AdbDisconnect_NoDevice_Text;
                    builder.WithButtons(
                        new ButtonInfo
                        {
                            Text = Strings.Prompt_AdbDisconnect_NoDevice_SideQuest,
                            OnClick = () => Util.OpenWebpage(Strings.Prompt_AdbDisconnect_NoDevice_SideQuest_Link)
                        }
                    );
                    break;
                case DisconnectionType.DeviceOffline:
                    builder.Title = Strings.Prompt_AdbDisconnect_Offline_Title;
                    builder.Text = Strings.Prompt_AdbDisconnect_Offline_Text;
                    break;
                case DisconnectionType.Unauthorized:
                    builder.Title = Strings.Prompt_AdbDisconnect_Unauthorized_Title;
                    builder.Text = Strings.Prompt_AdbDisconnect_Unauthorized_Text;
                    break;
                default:
                    throw new NotImplementedException($"Variant {type} has no fallback/dialogue box");
            }

            return builder.OpenDialogue(_mainWindow);
        }

        public Task<bool> PromptUnstrippedUnityUnavailable()
        {
            var builder = new DialogBuilder
            {
                Title = Strings.Prompt_NoUnstrippedUnity_Title,
                Text = Strings.Prompt_NoUnstrippedUnity_Text
            };
            builder.OkButton.Text = Strings.Generic_ContinueAnyway;

            return builder.OpenDialogue(_mainWindow);
        }

        public Task<bool> Prompt32Bit()
        {
            var builder = new DialogBuilder
            {
                Title = Strings.Prompt_32Bit_Title,
                Text = Strings.Prompt_32Bit_Text
            };
            builder.OkButton.Text = Strings.Generic_ContinueAnyway;

            return builder.OpenDialogue(_mainWindow);
        }

        public Task<bool> PromptUnknownModLoader()
        {
            var builder = new DialogBuilder
            {
                Title = Strings.Prompt_UnknownModLoader_Title,
                Text = Strings.Prompt_UnknownModLoader_Text
            };
            builder.OkButton.Text = Strings.Generic_ContinueAnyway;

            return builder.OpenDialogue(_mainWindow);
        }

        public Task PromptUpgradeFromOld()
        {
            var builder = new DialogBuilder
            {
                Title = Strings.Prompt_UpgradeFromOld_Title,
                Text = Strings.Prompt_UpgradeFromOld_Text,
                HideCancelButton = true
            };

            return builder.OpenDialogue(_mainWindow);
        }

        public async Task<AdbDevice?> PromptSelectDevice(List<AdbDevice> devices)
        {
            var viewModel = new SelectDeviceWindowViewModel(devices);
            var window = new SelectDeviceWindow
            {
                DataContext = viewModel,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            viewModel.DeviceSelected += (_, device) => window.Close();
            await window.ShowDialog(_mainWindow!);

            return viewModel.SelectedDevice;
        }

        public Task<bool> PromptMissingDowngradeAssetCrc(string fileName)
        {
            var builder = new DialogBuilder { Title = Strings.Prompt_MissingCrc_Title, Text = string.Format(Strings.Prompt_MissingCrc_Text, fileName) };
            builder.OkButton.Text = Strings.Generic_Continue;

            return builder.OpenDialogue(_mainWindow);
        }

        public Task<bool> PromptGameBroken(bool uninstalled, string? saveDataBackupPath, Exception cause)
        {
            var text = uninstalled ? Strings.Prompt_GameBroken_Uninstalled_Text : Strings.Prompt_GameBroken_NotUninstalled_Text;
            if (saveDataBackupPath != null)
            {
                text += "\n\n" + string.Format(Strings.Prompt_GameBroken_SaveDataBackup, saveDataBackupPath);
            }

            var builder = new DialogBuilder
            {
                Title = Strings.Prompt_GameBroken_Title,
                Text = text
            };
            builder.WithException(cause);
            // Closing the dialog returns false, which reloads
            builder.OkButton.Text = Strings.Prompt_GameBroken_Reload;
            builder.OkButton.ReturnValue = false;
            builder.CancelButton.Text = Strings.Prompt_GameBroken_Quit;
            builder.CancelButton.ReturnValue = true;

            return builder.OpenDialogue(_mainWindow);
        }
    }
}

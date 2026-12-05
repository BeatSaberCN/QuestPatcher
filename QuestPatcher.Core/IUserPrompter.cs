using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace QuestPatcher.Core
{
    public interface IUserPrompter
    {
        Task PromptUpdateAvailable(string latest);

        Task PromptUpdateCheckFailed(Exception? exception);

        Task<bool> PromptAdbDisconnect(DisconnectionType type);

        Task<AdbDevice?> PromptSelectDevice(List<AdbDevice> devices);

        Task<bool> PromptUnstrippedUnityUnavailable();

        Task<bool> Prompt32Bit();

        Task<bool> PromptUnknownModLoader();

        Task PromptUpgradeFromOld();

        Task<bool> PromptMissingDowngradeAssetCrc(string fileName);

        /// <summary>
        /// Tells the user that the game is broken and has to be installed again.
        /// </summary>
        /// <param name="uninstalled">Whether the broken game was uninstalled</param>
        /// <param name="saveDataBackupPath">The folder on the Quest with a copy of the save data, if there is one</param>
        /// <param name="cause">The error that broke the game</param>
        /// <returns>Whether to quit QuestPatcher. Otherwise QuestPatcher reloads.</returns>
        Task<bool> PromptGameBroken(bool uninstalled, string? saveDataBackupPath, Exception cause);
    }
}

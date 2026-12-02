using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using QuestPatcher.Core;
using QuestPatcher.Core.CoreMod;
using QuestPatcher.Core.CoreMod.Models;
using QuestPatcher.Core.Modding;
using QuestPatcher.Resources;
using Serilog;

namespace QuestPatcher;

/// <summary>
/// Checks the core mods and prompts the user about installing the missing ones.
/// Callers should hold the operation lock.
/// </summary>
public class CoreModsChecker
{
    /// <summary>
    /// The result of checking the core mods, including the user choices.
    /// </summary>
    private enum CoreModsCheckResult
    {
        /// <summary>
        /// All core mods are installed, or the missing ones were installed.
        /// </summary>
        Installed,

        /// <summary>
        /// Core mods are missing, and the user chose not to install them.
        /// </summary>
        Skipped,

        /// <summary>
        /// There are no core mods for the installed version, and the user acknowledged it.
        /// </summary>
        NotAvailable,

        /// <summary>
        /// Checking or installing the core mods failed, and the user chose to continue.
        /// </summary>
        Failed,

        /// <summary>
        /// The user cancelled.
        /// </summary>
        Cancelled
    }

    private readonly CoreModsManager _coreModsManager;
    private readonly InstallManager _installManager;
    private readonly Window _mainWindow;

    /// <summary>
    /// The result of the last check for the installed app. Null if not checked yet.
    /// </summary>
    private CoreModsCheckResult? _lastResult;

    public CoreModsChecker(CoreModsManager coreModsManager, InstallManager installManager, Window mainWindow)
    {
        _coreModsManager = coreModsManager;
        _installManager = installManager;
        _mainWindow = mainWindow;

        _installManager.PropertyChanged += (_, args) =>
        {
            // Reset the status when the installed app changes, e.g. the app is patched
            if (args.PropertyName == nameof(InstallManager.InstalledApp))
            {
                InvalidateCheck();
            }
        };
    }

    /// <summary>
    /// Checks the core mods, unless the user already chose to go on without them.
    /// </summary>
    /// <returns>Whether to go on installing mods. False if the user cancelled.</returns>
    public async Task<bool> EnsureCoreModsAsync()
    {
        var app = _installManager.InstalledApp;
        if (app is not { IsModded: true }) return true; // can't install mods before patching
        if (_lastResult is CoreModsCheckResult.Skipped or CoreModsCheckResult.NotAvailable) return true;

        var result = await CheckAndPromptAsync(false);
        _lastResult = result;
        return result != CoreModsCheckResult.Cancelled;
    }

    /// <summary>
    /// Checks the core mods against a refreshed index, regardless of the last result
    /// </summary>
    public async Task CheckCoreModsAsync()
    {
        var result = await CheckAndPromptAsync(true);
        // Other results of a manual check aren't choices the user made about installing mods, so they are not stored
        if (result != CoreModsCheckResult.Installed) return;

        _lastResult = result;
        var builder = new DialogBuilder
        {
            Title = Strings.CoreMods_AllInstalled_Title, Text = Strings.CoreMods_AllInstalled_Text,
            HideCancelButton = true
        };
        await builder.OpenDialogue(_mainWindow);
    }

    /// <summary>
    /// Makes the next <see cref="EnsureCoreModsAsync"/> check the core mods again,
    /// even if the user chose to go on without them.
    /// </summary>
    public void InvalidateCheck()
    {
        _lastResult = null;
    }

    private async Task<CoreModsCheckResult> CheckAndPromptAsync(bool manualCheck)
    {
        IReadOnlyList<CoreModData>? missingCoreMods;
        try
        {
            missingCoreMods = await _coreModsManager.VerifyCoreModsAsync(manualCheck);
        }
        catch (Exception e)
        {
            Log.Error(e, "Failed to check core mods");
            var builder = new DialogBuilder
            {
                Title = Strings.CoreMods_CheckFailed_Title, Text = Strings.CoreMods_CheckFailed_Text
            };
            builder.WithException(e);
            return await OpenFailureDialog(builder, manualCheck);
        }

        if (missingCoreMods == null)
        {
            // no core mods at all
            var builder = new DialogBuilder
            {
                Title = Strings.CoreMods_NotAvailable_Title,
                Text = string.Format(Strings.CoreMods_NotAvailable_Text,
                    _installManager.InstalledApp?.Version ?? "null"),
                HideCancelButton = manualCheck
            };
            builder.OkButton.Text = manualCheck
                ? Strings.CoreMods_NotAvailable_GotIt
                : Strings.CoreMods_NotAvailable_InstallAnyway;
            return await builder.OpenDialogue(_mainWindow)
                ? CoreModsCheckResult.NotAvailable
                : CoreModsCheckResult.Cancelled;
        }

        if (missingCoreMods.Count == 0) return CoreModsCheckResult.Installed;

        Log.Warning("Core Mods Missing: {Mods}", missingCoreMods);
        var skipped = false;
        var missingBuilder = new DialogBuilder
        {
            Title = Strings.CoreMods_Missing_Title,
            Text = Strings.CoreMods_Missing_Text
        };
        missingBuilder.OkButton.Text = Strings.CoreMods_Missing_Install;
        if (!manualCheck)
        {
            // Extra buttons come after OK and Cancel, so add Cancel again after Skip
            missingBuilder.HideCancelButton = true;
            missingBuilder.WithButtons(
                new ButtonInfo
                    { Text = Strings.CoreMods_Missing_Skip, CloseDialogue = true, OnClick = () => skipped = true },
                missingBuilder.CancelButton);
        }

        var install = await missingBuilder.OpenDialogue(_mainWindow);
        if (skipped)
        {
            Log.Information("Skipped installing core mods");
            return CoreModsCheckResult.Skipped;
        }

        if (!install) return CoreModsCheckResult.Cancelled;

        var modLoader = _installManager.InstalledApp?.ModLoader;
        if (modLoader == null)
        {
            Log.Warning("Can't install core mods without a mod loader");
            return CoreModsCheckResult.Failed;
        }

        try
        {
            Log.Information("Installing core mods");
            await _coreModsManager.InstallCoreModsAsync(missingCoreMods, modLoader.Value);
        }
        catch (Exception e)
        {
            Log.Error(e, "Failed to install core mods");
            return await OpenFailureDialog(CreateInstallFailedDialog(e), manualCheck);
        }

        return CoreModsCheckResult.Installed;
    }

    private async Task<CoreModsCheckResult> OpenFailureDialog(DialogBuilder builder, bool manualCheck)
    {
        if (manualCheck)
        {
            builder.HideCancelButton = true;
        }
        else
        {
            builder.OkButton.Text = Strings.Generic_ContinueAnyway;
        }

        return await builder.OpenDialogue(_mainWindow) ? CoreModsCheckResult.Failed : CoreModsCheckResult.Cancelled;
    }

    private static DialogBuilder CreateInstallFailedDialog(Exception exception)
    {
        var builder = new DialogBuilder();
        switch (exception)
        {
            case ModLoaderMismatchException e:
                builder.Title = Strings.Mod_WrongModLoader_Title;
                builder.Text = string.Format(Strings.Mod_WrongModLoader_Text, e.ModLoader, e.InstalledModLoader);
                break;
            case ModDowngradeException e:
                builder.Title = Strings.Mod_InstallFailed;
                builder.Text = string.Format(Strings.Mod_Downgrade_Error, e.ModId, e.ExistingVersion, e.NewVersion);
                break;
            case ModDependencyConflictException e:
                var lines = e.Conflicts.Select(conflict => string.Format(Strings.Mod_DependencyConflict_Detail,
                    conflict.DependantId, conflict.VersionRange, e.ModId, e.NewVersion));
                builder.Title = Strings.Mod_InstallFailed;
                builder.Text = string.Format(Strings.Mod_DependencyConflict_Error, e.ModId, e.NewVersion) + "\n" +
                               string.Join("\n", lines);
                break;
            default:
                builder.Title = Strings.Generic_Error;
                builder.Text = Strings.CoreMods_InstallFailed_Text;
                builder.WithException(exception);
                break;
        }

        return builder;
    }
}

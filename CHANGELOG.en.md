# Changelog

## 2.13.1 - 2026-12-26

* Updated Scotland2 for Beat Saber 1.47.0 and later
* Added an error dialog for unexpected crashes
* Each launch now has its own log file, and old logs are deleted automatically
* Bug fixes
    - Fixed "Restart App" not working on newer game versions
    - Fixed the game installer accepting APKs of other apps
    - Fixed creating a dump during another operation crashing the app
    - Fixed crashes when starting the ADB log, saving mods, or opening a folder fails
    - Fixed old content staying in the ADB log
    - Fixed startup taking too long when GitHub can't be reached
    - Fixed interrupted downloads not being handled properly
    - Fixed dialogs being hard to see on top of other windows

## 2.13.0 - 2026-12-06

* Restored the UI language option and localized all the
  features [#49](https://github.com/BeatSaberCN/QuestPatcher/pull/49)
* Patched games no longer trigger the "Restore App" prompt [#47](https://github.com/BeatSaberCN/QuestPatcher/pull/47)
* QuestPatcher now restores the previous state when installing the game fails during patching or
  downgrading [#50](https://github.com/BeatSaberCN/QuestPatcher/pull/50)
* Added a default mod source that follows the UI language
* Reworked backing up and restoring the save data
* Added the changelog to the update prompt
* Installed mods now show names and descriptions from the mod
  source [#37](https://github.com/BeatSaberCN/QuestPatcher/issues/37)
* Added the option to skip installing missing core mods
* Added a core mods check before installing mods from the mod browser
* Added an Expert Mode option to block mod downgrades
* Patching (not repatching) now always deletes all mods
* The modloader mismatch dialog now points to "Repatch App" in Tools
* Supported recovering the mod list from installed mods when its file can't be read
* "Delete All Mods" now deletes mod folders directly
* Removed the Icey installer
* Added missing Chinese translations
* Upgraded to .NET 10 [#41](https://github.com/BeatSaberCN/QuestPatcher/pull/41)
* Various code and error handling improvements
* Bug fixes
    - Fixed wrong data being saved when a download fails
    - Fixed outdated download caches not being updated [#44](https://github.com/BeatSaberCN/QuestPatcher/pull/44)
    - Fixed adb occasionally not being found
    - Fixed mod file copy types being duplicated after reloading
    - Fixed the pushed APK not being deleted after a failed install
    - Fixed legacy mods being deleted after an ADB error
    - Fixed startup failing on a malformed modded tag
    - Fixed repatching showing success after it failed or was cancelled
    - Fixed dropping a link during an operation unlocking the UI
    - Fixed outdated game info after a failed patch or
      downgrade [#30](https://github.com/BeatSaberCN/QuestPatcher/issues/30)
    - Fixed checking whether a file exists on the Quest
    - Fixed commands being treated as successful when the device disconnects
    - Fixed the mod browser not updating after switching mod sources

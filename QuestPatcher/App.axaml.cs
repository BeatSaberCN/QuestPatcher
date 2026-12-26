using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Logging;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using QuestPatcher.Core;
using QuestPatcher.Models;
using QuestPatcher.Resources;
using QuestPatcher.Services;
using Serilog;
using LogEventLevel = Serilog.Events.LogEventLevel;

namespace QuestPatcher
{
    public class App : Application
    {
        private QuestPatcherUiService? _questPatcherService;
        private bool _isShowingError;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private void LogCriticalError(Exception ex)
        {
            try
            {
                // Save the exception to a file on your desktop.
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string guid = Guid.NewGuid().ToString();

                string crashPath = Path.Combine(desktopPath, $"QuestPatcher-CRASH-{guid}.txt");
                using var stream = File.Create(crashPath);
                using var writer = new StreamWriter(stream);

                var specialFolders = new SpecialFolders();

                writer.WriteLine($"QuestPatcher Unhandled Exception (version {VersionUtil.QuestPatcherVersion})");
                writer.WriteLine($"Full log here: {specialFolders.LogsFolder}");
                writer.WriteLine();
                writer.WriteLine(ex.ToString());
            }
            catch (Exception crashSaveEx)
            {
                Log.Fatal(crashSaveEx, "Failed to save crash log");
            }

            Log.Fatal(ex, "Unhandled exception!");
        }

        private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs args)
        {
            if (!args.IsTerminating)
            {
                return;
            }

            LogCriticalError((Exception) args.ExceptionObject);
            if (args.IsTerminating)
            {
                Log.CloseAndFlush();
            }
        }

        private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            // The app keeps running, this isn't a crash
            Log.Error(args.Exception, "Unobserved task exception");
        }

        private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs args)
        {
            Log.Error(args.Exception, "Unhandled exception on the UI thread");
            args.Handled = true;

            var exception = args.Exception;
            Dispatcher.UIThread.Post(() => _ = ShowUnhandledError(exception));
        }

        /// <summary>
        /// Shows a dialog for an unhandled exception, then quits once it is closed. Does nothing if one is already open.
        /// </summary>
        private async Task ShowUnhandledError(Exception ex)
        {
            if (_isShowingError) return;
            _isShowingError = true;
            try
            {
                var dialog = new DialogBuilder
                {
                    Title = Strings.Generic_Error,
                    Text = Strings.Generic_CheckLogs,
                    HideCancelButton = true
                };
                dialog.OkButton.Text = Strings.Generic_Quit_QP;
                dialog.WithException(ex);

                var parent = FindTopWindow();
                await dialog.OpenDialogue(parent,
                    parent == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner);
            }
            catch (Exception dialogEx)
            {
                Log.Error(dialogEx, "Failed to show the error dialog");
                LogCriticalError(ex); // Otherwise the user wouldn't know why the app quit
            }

            if (_questPatcherService != null)
            {
                _questPatcherService.ExitApplication();
            }
            else
            {
                // Failed during early startup
                (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            }
        }

        /// <returns>The main window or the innermost dialog open on it, or null if the main window isn't visible</returns>
        private Window? FindTopWindow()
        {
            var window = _questPatcherService?.MainWindow;
            if (window is not { IsVisible: true }) return null;

            while (window.OwnedWindows.LastOrDefault(owned => owned.IsVisible) is { } owned)
            {
                window = owned;
            }

            return window;
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;

                try
                {
                    _questPatcherService = new QuestPatcherUiService(desktop);
                    Logger.Sink = new SerilogSink
                    {
                        Logger = Log.Logger,
                        LogLevel = LogEventLevel.Warning
                    };

                    desktop.Exit += (_, _) =>
                    {
                        _questPatcherService.CleanUp();
                    };
                }
                catch (Exception ex)
                {
                    // Load the default dark theme if we crashed so early in startup that themes hadn't yet been loaded
                    if (Styles.Count == 1)
                    {
                        Styles.Insert(0,
                            Theme.LoadEmbeddedTheme("Styles/Themes/QuestPatcherDark.axaml", "Dark").ThemeStying);
                    }

                    string title;
                    string text;
                    try
                    {
                        title = Strings.Loading_CriticalError_Title;
                        text = Strings.Loading_CriticalError_Text;
                    }
                    catch (Exception e)
                    {
                        // In case the resources failed to load
                        title = "Critical Error";
                        text = "QuestPatcher encountered a critical error during early startup, which was unrecoverable.";
                        Log.Error(e, "Failed to load critical error message from resource, using default");
                    }

                    var dialog = new DialogBuilder
                    {
                        Title = title,
                        Text = text,
                        HideCancelButton = true
                    };
                    dialog.WithException(ex);
                    dialog.OpenDialogue(null, WindowStartupLocation.CenterScreen);
                }
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}

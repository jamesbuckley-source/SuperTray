using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using SuperTray.ViewModels;

namespace SuperTray;

/// <summary>
/// Provides application-specific behavior, single-instance lifecycle enforcement, and startup minimization.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceKey = "SuperTray_SingleInstance";

    private AppInstance? _registeredInstance;
    private MainWindow? _mainWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    public static MainWindow? CurrentMainWindow => (Current as App)?._mainWindow;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool launchedFromStartupTask = false;

        try
        {
            AppInstance currentInstance = AppInstance.GetCurrent();
            AppActivationArguments activationArgs = currentInstance.GetActivatedEventArgs();
            launchedFromStartupTask = activationArgs.Kind == ExtendedActivationKind.StartupTask;

            AppInstance registered = AppInstance.FindOrRegisterForKey(SingleInstanceKey);

            if (!registered.IsCurrent)
            {
                await Task.Run(async () =>
                {
                    await registered.RedirectActivationToAsync(activationArgs);
                });
                Exit();
                return;
            }

            _registeredInstance = registered;
            _registeredInstance.Activated += OnAppInstanceActivated;
        }
        catch (Exception ex)
        {
            LogStartupDiagnostic("Single-instance registration skipped", ex);
        }

        try
        {
            bool startMinimized = launchedFromStartupTask || ShouldStartMinimized(args);

            var viewModel = new MainViewModel();
            _mainWindow = new MainWindow(viewModel);

            // Show the window immediately on normal launch so users never wait on async initialization.
            if (!startMinimized)
            {
                _mainWindow.Activate();
            }

            await _mainWindow.InitializeAsync();
            _mainWindow.EnsureTrayIconCreated();

            if (startMinimized && !viewModel.BackgroundModeEnabled)
            {
                _mainWindow.Activate();
            }
        }
        catch (Exception ex)
        {
            LogStartupDiagnostic("Unhandled startup exception", ex);
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogStartupDiagnostic("Unhandled UI exception", e.Exception);
    }

    private static void LogStartupDiagnostic(string context, Exception ex)
    {
        try
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SuperTray");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "crash.log");
            string entry = $"[{DateTimeOffset.Now:O}] {context}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(logPath, entry);
        }
        catch
        {
            // Never throw while logging diagnostics.
        }
    }

    private void OnAppInstanceActivated(object? sender, AppActivationArguments args)
    {
        MainWindow? window = _mainWindow;
        if (window is null)
        {
            return;
        }

        window.DispatcherQueue.TryEnqueue(() =>
        {
            window.RestoreFromTray();
        });
    }

    private static bool ShouldStartMinimized(LaunchActivatedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.Arguments) &&
            args.Arguments.Contains("--minimized", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            // Ignore command-line inspection errors.
        }

        return false;
    }
}

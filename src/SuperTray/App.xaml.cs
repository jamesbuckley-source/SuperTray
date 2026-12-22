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
    }

    public static MainWindow? CurrentMainWindow => (Current as App)?._mainWindow;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            AppInstance currentInstance = AppInstance.GetCurrent();
            AppInstance registered = AppInstance.FindOrRegisterForKey(SingleInstanceKey);

            if (!registered.IsCurrent)
            {
                AppActivationArguments activationArgs = currentInstance.GetActivatedEventArgs();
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
        catch
        {
            // Continue startup if AppLifecycle single-instance registration is unavailable.
        }

        bool startMinimized = ShouldStartMinimized(args);

        var viewModel = new MainViewModel();
        _mainWindow = new MainWindow(viewModel);

        await _mainWindow.InitializeAsync();
        _mainWindow.EnsureTrayIconCreated();

        if (!startMinimized || !viewModel.BackgroundModeEnabled)
        {
            _mainWindow.Activate();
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

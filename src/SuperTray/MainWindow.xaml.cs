using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using SuperTray.ViewModels;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace SuperTray;

/// <summary>
/// Top-level WinUI 3 application window hosting <see cref="Views.MainPage"/>, Mica backdrop, custom titlebar, and tray minimize-on-close behavior.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int DefaultLogicalWidth = 780;
    private const int DefaultLogicalHeight = 700;
    private const int MinimumLogicalWidth = 620;
    private const int MinimumLogicalHeight = 520;

    private bool _isExiting;

    public MainWindow()
        : this(new MainViewModel())
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        InitializeComponent();
        MainPageHost.AttachWindow(this, ViewModel);

        ConfigureWindowChromeAndSizing();

        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnWindowClosed;
    }

    public MainViewModel ViewModel { get; }

    public Task InitializeAsync()
    {
        return MainPageHost.InitializeAsync();
    }

    public void EnsureTrayIconCreated()
    {
        MainPageHost.EnsureTrayIconCreated();
    }

    public void RestoreFromTray()
    {
        try
        {
            AppWindow.Show();
            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Activate();
        }
        catch
        {
            Activate();
        }
    }

    public void RequestExit()
    {
        _isExiting = true;
        MainPageHost.DisposeTrayIcon();
        Close();
    }

    public void UpdateTitleBarCaptionColors(bool isDark)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        AppWindowTitleBar titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (isDark)
        {
            titleBar.ButtonForegroundColor = Colors.White;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedForegroundColor = Colors.White;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(140, 255, 255, 255);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(24, 255, 255, 255);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(40, 255, 255, 255);
        }
        else
        {
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 24, 24, 27);
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonPressedForegroundColor = Colors.Black;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(140, 24, 24, 27);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(18, 0, 0, 0);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(32, 0, 0, 0);
        }
    }

    private void ConfigureWindowChromeAndSizing()
    {
        Title = "SuperTray";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(MainPageHost.TitleBarElement);

        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icoPath))
        {
            AppWindow.SetIcon(icoPath);
        }

        double scale = GetDpiScale();
        int width = (int)Math.Round(DefaultLogicalWidth * scale);
        int height = (int)Math.Round(DefaultLogicalHeight * scale);
        AppWindow.Resize(new SizeInt32(width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(MinimumLogicalWidth * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(MinimumLogicalHeight * scale);
        }
    }

    private double GetDpiScale()
    {
        try
        {
            nint hwnd = WindowNative.GetWindowHandle(this);
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi >= 96)
            {
                return dpi / 96.0;
            }
        }
        catch
        {
            // Fallback to 100% scale if GetDpiForWindow is unavailable.
        }

        return 1.0;
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_isExiting && ViewModel.BackgroundModeEnabled && ViewModel.MinimizeToTrayOnClose)
        {
            args.Cancel = true;
            MainPageHost.ShowTrayIcon();
            AppWindow.Hide();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        AppWindow.Closing -= OnAppWindowClosing;
        Closed -= OnWindowClosed;
        MainPageHost.Cleanup();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}

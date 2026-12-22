using System.Diagnostics;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace SuperTray.Services;

/// <summary>
/// Manages Windows startup registration for both MSIX (<see cref="StartupTask"/>) and Portable (<c>HKCU\...\Run</c>) deployments.
/// </summary>
public sealed class StartupRegistrationService
{
    public const string StartupTaskId = "SuperTrayStartupTask";
    private const string RunRegistrySubKey = @"Software\Microsoft\CurrentVersion\Run";
    private const string RunValueName = "SuperTray";

    /// <summary>
    /// Checks whether SuperTray is currently enabled to run at user sign-in.
    /// </summary>
    public async Task<bool> IsStartupEnabledAsync()
    {
        if (PackageEnvironment.IsPackaged())
        {
            try
            {
                StartupTask task = await StartupTask.GetAsync(StartupTaskId);
                return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: false);
            string? value = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Enables or disables SuperTray startup registration, returning the resulting state and an optional user-facing message.
    /// </summary>
    public async Task<(bool Enabled, string? Message)> SetStartupEnabledAsync(bool enable)
    {
        if (PackageEnvironment.IsPackaged())
        {
            return await SetPackagedStartupAsync(enable);
        }

        return SetUnpackagedStartup(enable);
    }

    private static async Task<(bool Enabled, string? Message)> SetPackagedStartupAsync(bool enable)
    {
        try
        {
            StartupTask task = await StartupTask.GetAsync(StartupTaskId);

            if (enable)
            {
                switch (task.State)
                {
                    case StartupTaskState.Enabled:
                    case StartupTaskState.EnabledByPolicy:
                        return (true, null);

                    case StartupTaskState.DisabledByUser:
                        return (false, "Startup was disabled by user in Task Manager or Windows Settings (Apps > Startup). Enable SuperTray there to run at sign-in.");

                    case StartupTaskState.DisabledByPolicy:
                        return (false, "Startup is disabled by system policy.");

                    case StartupTaskState.Disabled:
                    default:
                        StartupTaskState requestedState = await task.RequestEnableAsync();
                        return requestedState switch
                        {
                            StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => (true, null),
                            StartupTaskState.DisabledByUser => (false, "Startup was disabled in Task Manager or Windows Settings (Apps > Startup). Enable SuperTray there to run at sign-in."),
                            StartupTaskState.DisabledByPolicy => (false, "Startup is disabled by system policy."),
                            _ => (false, "Windows did not enable the SuperTray startup task.")
                        };
                }
            }
            else
            {
                if (task.State == StartupTaskState.Enabled)
                {
                    task.Disable();
                    return (false, null);
                }

                if (task.State == StartupTaskState.EnabledByPolicy)
                {
                    return (true, "Startup is enforced by system policy and cannot be disabled here.");
                }

                return (false, null);
            }
        }
        catch (Exception ex)
        {
            return (false, $"Failed to update MSIX startup task: {ex.Message}");
        }
    }

    private static (bool Enabled, string? Message) SetUnpackagedStartup(bool enable)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RunRegistrySubKey, writable: true);
            if (key is null)
            {
                return (!enable, @"Unable to open HKCU\Software\Microsoft\CurrentVersion\Run.");
            }

            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    using Process current = Process.GetCurrentProcess();
                    exePath = current.MainModule?.FileName;
                }

                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return (false, "Unable to determine the SuperTray executable path for startup registration.");
                }

                key.SetValue(RunValueName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
                return (true, null);
            }

            key.DeleteValue(RunValueName, throwOnMissingValue: false);
            return (false, null);
        }
        catch (Exception ex)
        {
            return (!enable, $"Failed to update startup registry entry: {ex.Message}");
        }
    }
}

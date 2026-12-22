using System.Diagnostics;
using System.Runtime.InteropServices;
using SuperTray.Core.Interfaces;

namespace SuperTray.Services;

/// <summary>
/// Inspects running Windows processes using <c>PROCESS_QUERY_LIMITED_INFORMATION</c> and <c>QueryFullProcessImageNameW</c>.
/// </summary>
public sealed class WindowsProcessInspector : IProcessInspector
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;

    /// <inheritdoc />
    public IReadOnlySet<string> GetRunningExecutablePathsAndNames()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return result;
        }

        foreach (Process proc in processes)
        {
            try
            {
                string? processName = null;
                try
                {
                    processName = proc.ProcessName;
                }
                catch
                {
                    // Process may have exited or denied access.
                }

                if (!string.IsNullOrWhiteSpace(processName))
                {
                    result.Add(processName.Trim().ToLowerInvariant() + ".exe");
                }

                int pid = proc.Id;
                if (pid <= 4)
                {
                    continue;
                }

                string? fullPath = TryGetFullImagePath(pid);
                if (!string.IsNullOrWhiteSpace(fullPath))
                {
                    string normalizedFullPath = fullPath.Trim().ToLowerInvariant();
                    result.Add(normalizedFullPath);

                    string fileName = Path.GetFileName(normalizedFullPath);
                    if (!string.IsNullOrWhiteSpace(fileName))
                    {
                        result.Add(fileName);
                    }
                }
            }
            catch
            {
                // Ignore transient or inaccessible processes.
            }
            finally
            {
                proc.Dispose();
            }
        }

        return result;
    }

    private static string? TryGetFullImagePath(int processId)
    {
        IntPtr hProcess = IntPtr.Zero;
        try
        {
            hProcess = OpenProcess(ProcessQueryLimitedInformation, bInheritHandle: false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return null;
            }

            char[] buffer = new char[1024];
            uint size = (uint)buffer.Length;

            if (!QueryFullProcessImageNameW(hProcess, 0, buffer, ref size))
            {
                if (Marshal.GetLastWin32Error() == ErrorInsufficientBuffer)
                {
                    buffer = new char[4096];
                    size = (uint)buffer.Length;
                    if (!QueryFullProcessImageNameW(hProcess, 0, buffer, ref size))
                    {
                        return null;
                    }
                }
                else
                {
                    return null;
                }
            }

            return size > 0 ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            if (hProcess != IntPtr.Zero)
            {
                CloseHandle(hProcess);
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}

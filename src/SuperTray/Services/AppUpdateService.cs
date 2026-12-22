using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SuperTray.Core.Models;
using SuperTray.Core.Services;

namespace SuperTray.Services;

/// <summary>
/// Checks GitHub Releases for newer versions of SuperTray, verifies SHA-256 checksums,
/// downloads matching MSIX or Portable packages, and launches the platform update flow.
/// </summary>
public sealed class AppUpdateService : IDisposable
{
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);

    private readonly HttpClient _httpClient;
    private bool _disposed;

    public AppUpdateService()
    {
        CurrentVersion = ResolveCurrentVersion();

        _httpClient = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"SuperTray/{CurrentVersionDisplay}");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
    }

    /// <summary>
    /// Gets the normalized version of the running SuperTray instance.
    /// </summary>
    public Version CurrentVersion { get; }

    /// <summary>
    /// Gets the display string for <see cref="CurrentVersion"/> (e.g. <c>v1.1.0</c>).
    /// </summary>
    public string CurrentVersionDisplay =>
        $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";

    /// <summary>
    /// Gets the current process CPU architecture token (<c>"ARM64"</c> or <c>"x64"</c>).
    /// </summary>
    public string Architecture =>
        RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64
            ? "ARM64"
            : "x64";

    /// <summary>
    /// Queries GitHub Releases for the latest published release and checks whether an update is available.
    /// </summary>
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(MetadataTimeout);

            using HttpResponseMessage response = await _httpClient
                .GetAsync(GitHubReleaseParser.LatestReleaseApiUrl, timeoutCts.Token)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return UpdateCheckResult.NoReleases(CurrentVersion);
            }

            if (!response.IsSuccessStatusCode)
            {
                return UpdateCheckResult.Error(
                    CurrentVersion,
                    $"GitHub returned HTTP {(int)response.StatusCode}.");
            }

            string json = await response.Content
                .ReadAsStringAsync(timeoutCts.Token)
                .ConfigureAwait(false);

            return GitHubReleaseParser.ParseLatestReleaseJson(
                json,
                CurrentVersion,
                PackageEnvironment.IsPackaged(),
                Architecture);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return UpdateCheckResult.Error(CurrentVersion, "Update check timed out.");
        }
        catch (Exception ex)
        {
            return UpdateCheckResult.Error(CurrentVersion, ex.Message);
        }
    }

    /// <summary>
    /// Downloads the update asset, verifies its SHA-256 checksum when available, extracts it,
    /// and launches the MSIX installer or portable self-replacement script.
    /// </summary>
    public async Task<(bool LaunchedUpdater, bool ShouldExitForPortableSwap, string? ErrorMessage)> DownloadAndApplyUpdateAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(update);

        if (string.IsNullOrWhiteSpace(update.AssetDownloadUrl) ||
            !Uri.TryCreate(update.AssetDownloadUrl, UriKind.Absolute, out Uri? assetUri) ||
            !string.Equals(assetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return (false, false, "Update download URL is missing or not a valid HTTPS URI.");
        }

        string safeTag = SanitizePathSegment(update.LatestTag, "latest");
        string rawFileName = !string.IsNullOrWhiteSpace(update.AssetFileName)
            ? update.AssetFileName
            : Path.GetFileName(assetUri.LocalPath);
        string assetFileName = SanitizeFileName(rawFileName, "SuperTray-Update.zip");

        string tempDir = Path.Combine(
            Path.GetTempPath(),
            $"SuperTray-Update-{safeTag}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        string zipPath = Path.Combine(tempDir, assetFileName);

        try
        {
            using (var downloadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                downloadCts.CancelAfter(DownloadTimeout);

                using HttpResponseMessage response = await _httpClient
                    .GetAsync(assetUri, HttpCompletionOption.ResponseHeadersRead, downloadCts.Token)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    TryDeleteDirectory(tempDir);
                    return (false, false, $"Failed to download update: GitHub returned HTTP {(int)response.StatusCode}.");
                }

                long? contentLength = response.Content.Headers.ContentLength;
                long totalBytes = contentLength is > 0
                    ? contentLength.Value
                    : (update.AssetSizeBytes > 0 ? update.AssetSizeBytes : -1L);

                await using Stream networkStream = await response.Content
                    .ReadAsStreamAsync(downloadCts.Token)
                    .ConfigureAwait(false);
                await using var fileStream = new FileStream(
                    zipPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true);

                byte[] buffer = new byte[81920];
                long totalRead = 0;
                double lastReported = -1.0;

                progress?.Report(0.0);

                while (true)
                {
                    int bytesRead = await networkStream
                        .ReadAsync(buffer, downloadCts.Token)
                        .ConfigureAwait(false);
                    if (bytesRead == 0)
                    {
                        break;
                    }

                    await fileStream
                        .WriteAsync(buffer.AsMemory(0, bytesRead), downloadCts.Token)
                        .ConfigureAwait(false);

                    totalRead += bytesRead;

                    if (progress is not null && totalBytes > 0)
                    {
                        double percent = Math.Clamp((double)totalRead * 100.0 / totalBytes, 0.0, 100.0);
                        if (percent - lastReported >= 0.5 || percent >= 100.0)
                        {
                            lastReported = percent;
                            progress.Report(percent);
                        }
                    }
                }

                await fileStream.FlushAsync(downloadCts.Token).ConfigureAwait(false);
                progress?.Report(100.0);
            }

            if (!string.IsNullOrWhiteSpace(update.ChecksumsAssetUrl) &&
                !string.IsNullOrWhiteSpace(update.AssetFileName) &&
                Uri.TryCreate(update.ChecksumsAssetUrl, UriKind.Absolute, out Uri? sumsUri) &&
                string.Equals(sumsUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                string? expectedHash = await TryFetchExpectedSha256Async(
                        sumsUri,
                        update.AssetFileName,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(expectedHash))
                {
                    await using var verifyStream = new FileStream(
                        zipPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        bufferSize: 81920,
                        useAsync: true);

                    byte[] hashBytes = await SHA256
                        .HashDataAsync(verifyStream, cancellationToken)
                        .ConfigureAwait(false);
                    string actualHash = Convert.ToHexString(hashBytes);

                    if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteDirectory(tempDir);
                        return (false, false, "Downloaded update failed SHA-256 integrity verification.");
                    }
                }
            }

            string extractDir = Path.Combine(tempDir, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            if (PackageEnvironment.IsPackaged())
            {
                string? installScript = Directory
                    .EnumerateFiles(extractDir, "install-msix.ps1", SearchOption.AllDirectories)
                    .FirstOrDefault();

                if (string.IsNullOrWhiteSpace(installScript))
                {
                    TryDeleteDirectory(tempDir);
                    return (false, false, "The downloaded MSIX package did not contain install-msix.ps1.");
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{installScript}\" -LaunchAfterInstall",
                    WorkingDirectory = Path.GetDirectoryName(installScript) ?? extractDir,
                    UseShellExecute = true
                });

                return (true, false, null);
            }

            string portableSourceDir = ResolvePortablePayloadDirectory(extractDir);
            string portableTargetDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            string helperScriptPath = Path.Combine(tempDir, "apply-portable-update.ps1");

            string scriptContent = BuildPortableUpdateScript(
                Environment.ProcessId,
                portableSourceDir,
                portableTargetDir,
                tempDir);

            await File.WriteAllTextAsync(
                    helperScriptPath,
                    scriptContent,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
                    cancellationToken)
                .ConfigureAwait(false);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{helperScriptPath}\"",
                WorkingDirectory = tempDir,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            return (true, true, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryDeleteDirectory(tempDir);
            return (false, false, "Downloading the update timed out.");
        }
        catch (Exception ex)
        {
            TryDeleteDirectory(tempDir);
            return (false, false, ex.Message);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
    }

    private async Task<string?> TryFetchExpectedSha256Async(
        Uri checksumsUri,
        string assetFileName,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(MetadataTimeout);

            using HttpResponseMessage response = await _httpClient
                .GetAsync(checksumsUri, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string sumsText = await response.Content
                .ReadAsStringAsync(timeoutCts.Token)
                .ConfigureAwait(false);

            return GitHubReleaseParser.ParseExpectedSha256(sumsText, assetFileName);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Checksum manifest fetch is best-effort if unavailable or timed out.
            return null;
        }
    }

    private static Version ResolveCurrentVersion()
    {
        if (PackageEnvironment.IsPackaged())
        {
            try
            {
                Windows.ApplicationModel.PackageVersion v = Windows.ApplicationModel.Package.Current.Id.Version;
                return new Version(v.Major, v.Minor, v.Build, v.Revision);
            }
            catch
            {
                // Fall back to executing assembly version if Package.Current is unavailable.
            }
        }

        Version assemblyVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
        return GitHubReleaseParser.NormalizeVersion(assemblyVersion);
    }

    private static string ResolvePortablePayloadDirectory(string extractDir)
    {
        string directExe = Path.Combine(extractDir, "SuperTray.exe");
        if (File.Exists(directExe))
        {
            return Path.TrimEndingDirectorySeparator(extractDir);
        }

        string? nestedExe = Directory
            .EnumerateFiles(extractDir, "SuperTray.exe", SearchOption.AllDirectories)
            .FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(nestedExe))
        {
            string? nestedDir = Path.GetDirectoryName(nestedExe);
            if (!string.IsNullOrWhiteSpace(nestedDir))
            {
                return Path.TrimEndingDirectorySeparator(nestedDir);
            }
        }

        return Path.TrimEndingDirectorySeparator(extractDir);
    }

    private static string BuildPortableUpdateScript(
        int processId,
        string sourceDir,
        string targetDir,
        string tempRootDir)
    {
        string escapedSource = EscapePowerShellSingleQuoted(sourceDir);
        string escapedTarget = EscapePowerShellSingleQuoted(targetDir);
        string escapedTempRoot = EscapePowerShellSingleQuoted(tempRootDir);

        return $$"""
            $ErrorActionPreference = 'Stop'
            $targetPid = {{processId}}
            $src = '{{escapedSource}}'
            $dst = '{{escapedTarget}}'
            $tempRoot = '{{escapedTempRoot}}'

            for ($i = 0; $i -lt 30; $i++) {
                $proc = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
                if (-not $proc) {
                    break
                }
                Start-Sleep -Milliseconds 500
            }

            $copied = $false
            for ($attempt = 0; $attempt -lt 3; $attempt++) {
                try {
                    Copy-Item -Path "$src\*" -Destination "$dst" -Recurse -Force
                    $copied = $true
                    break
                }
                catch {
                    if ($attempt -eq 2) {
                        throw
                    }
                    Start-Sleep -Milliseconds 500
                }
            }

            if ($copied) {
                $exePath = Join-Path $dst 'SuperTray.exe'
                if (Test-Path $exePath) {
                    Start-Process -FilePath $exePath -WorkingDirectory $dst
                }
            }

            Start-Sleep -Milliseconds 500
            Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
            """;
    }

    private static string EscapePowerShellSingleQuoted(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private static string SanitizePathSegment(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        char[] invalidChars = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        foreach (char ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch) || Array.IndexOf(invalidChars, ch) >= 0 || ch is '/' or '\\')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(ch);
            }
        }

        string sanitized = sb.ToString().Trim('_');
        return string.IsNullOrWhiteSpace(sanitized) ? fallback : sanitized;
    }

    private static string SanitizeFileName(string? value, string fallback)
    {
        string fileName = Path.GetFileName(value ?? string.Empty);
        return SanitizePathSegment(fileName, fallback);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors for temporary update directories.
        }
    }
}

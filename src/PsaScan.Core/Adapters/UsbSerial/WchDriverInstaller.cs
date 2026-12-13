namespace PsaScan.Core.Adapters.UsbSerial;

public enum InstallOutcome { Installed, Cancelled, DownloadFailed, BadSignature, LaunchFailed, NotWindows }

public sealed record InstallResult(InstallOutcome Outcome, string Message);

/// <summary>
/// Installs WCH's official CH340/CH341 driver on Windows: download from WCH over HTTPS to the temp folder,
/// check the Authenticode signature is valid and from Nanjing Qinheng Microelectronics (WCH), then run it
/// with the OS admin prompt and wait. The downloaded file is always deleted afterwards; nothing from WCH is
/// kept or shipped. Never throws: every failure becomes an <see cref="InstallResult"/>.
/// <para>
/// Known gap (accepted): between the signature check and the launch, another process running as the same
/// user could swap the file in the user's temp folder. Such a process already has the user's rights; the
/// window is kept short (verify, then launch straight away).
/// </para>
/// </summary>
public sealed class WchDriverInstaller
{
    public const string DownloadUrl = "https://www.wch-ic.com/download/file?id=65";
    public const string PageUrl = "https://www.wch-ic.com/downloads/CH341SER_EXE.html";
    public const string RequiredSigner = "Nanjing Qinheng Microelectronics";
    public const long MaxDownloadBytes = 50L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly ISignatureVerifier _verifier;
    private readonly IElevatedLauncher _launcher;
    private readonly Func<string> _tempFolder;
    private readonly bool _isWindows;

    public WchDriverInstaller(HttpClient http, ISignatureVerifier verifier, IElevatedLauncher launcher,
        Func<string> tempFolder, bool isWindows)
    {
        _http = http;
        _verifier = verifier;
        _launcher = launcher;
        _tempFolder = tempFolder;
        _isWindows = isWindows;
    }

    public async Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct)
    {
        if (!_isWindows)
            return new InstallResult(InstallOutcome.NotWindows, "Driver install is only needed on Windows.");

        string? path = null;
        try
        {
            try
            {
                path = Path.Combine(_tempFolder(), $"PsaScan-CH341SER-{Guid.NewGuid():N}.exe");
                await DownloadAsync(path, progress, ct).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // No internet, proxy, HTTP error, non-HTTPS, too big, disk error or cancelled.
                return new InstallResult(InstallOutcome.DownloadFailed,
                    $"Couldn't download the driver from WCH. You can get it yourself from {PageUrl}.");
            }

            if (!IsSignedByWch(path))
                return new InstallResult(InstallOutcome.BadSignature,
                    "The downloaded file wasn't signed by WCH, so PSA Scan didn't run it. "
                    + $"Get the driver yourself from {PageUrl}.");

            try
            {
                // The exit code isn't documented by WCH; the caller re-checks the adapter afterwards.
                await _launcher.RunElevatedAndWaitAsync(path, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new InstallResult(InstallOutcome.Cancelled, "Install cancelled.");
            }
            catch (Exception e)
            {
                return new InstallResult(InstallOutcome.LaunchFailed,
                    $"Couldn't start the driver installer: {e.Message.TrimEnd('.')}.");
            }

            return new InstallResult(InstallOutcome.Installed,
                "Driver installed. Unplug the adapter and plug it back in.");
        }
        finally
        {
            if (path != null) TryDelete(path);
        }
    }

    private bool IsSignedByWch(string path)
    {
        try
        {
            var check = _verifier.Verify(path);
            return check.Valid
                   && check.SignerSubject != null
                   && check.SignerSubject.Contains(RequiredSigner, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task DownloadAsync(string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DownloadUrl);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        // Redirects are followed by the handler; wherever we ended up must still be HTTPS.
        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null || finalUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Download didn't stay on HTTPS.");

        var total = response.Content.Headers.ContentLength;
        if (total > MaxDownloadBytes)
            throw new InvalidOperationException("Download is too big.");

        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);

        var buffer = new byte[81920];
        long done = 0;
        progress?.Report(0);
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            done += read;
            if (done > MaxDownloadBytes) throw new InvalidOperationException("Download is too big.");
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total.Value));
        }

        if (total.HasValue && done != total.Value)
            throw new IOException("Download ended early.");

        ct.ThrowIfCancellationRequested();
        progress?.Report(1.0);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* still in use or already gone; it's in the temp folder */ }
    }
}

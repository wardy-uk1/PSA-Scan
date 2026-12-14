using System.Security.Cryptography.X509Certificates;

namespace PsaScan.Core.Adapters.UsbSerial;

public enum InstallOutcome { Installed, Cancelled, DownloadFailed, BadSignature, LaunchFailed, NotWindows }

public sealed record InstallResult(InstallOutcome Outcome, string Message);

/// <summary>Installs the WCH driver; an interface so view-models can be tested with a fake.</summary>
public interface IDriverInstaller
{
    Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct);
}

/// <summary>
/// Installs WCH's official CH340/CH341 driver on Windows: download from WCH over HTTPS into a new private
/// subfolder of the temp folder, check the Authenticode signature is valid and that the signer's
/// organisation (O=) is Nanjing Qinheng Microelectronics (WCH), then run it with the OS admin prompt and wait.
/// The subfolder is always deleted afterwards; nothing from WCH is kept or shipped. Never throws: every
/// failure becomes an <see cref="InstallResult"/>.
/// <para>
/// Tamper protection: after the download the file is reopened read-only with <see cref="FileShare.Read"/>
/// and that handle is held through the signature check and until the installer exits, so nothing can
/// rewrite or replace it in between. The installer runs from its own fresh subfolder so no other files
/// in the temp folder (e.g. planted DLLs) sit next to it.
/// </para>
/// <para>
/// The download fails (<see cref="InstallOutcome.DownloadFailed"/>) if no bytes arrive for the idle timeout
/// (<see cref="DefaultIdleTimeout"/>, 30 s); a slow but steady download is never cut off.
/// </para>
/// <para>
/// Cancellation applies to the download and signature check only (→ <see cref="InstallOutcome.Cancelled"/>). Once the installer has started, PSA Scan
/// waits for it to exit (the user closes WCH's window); it can't be cancelled from PSA Scan.
/// </para>
/// </summary>
public sealed class WchDriverInstaller : IDriverInstaller
{
    public const string DownloadUrl = "https://www.wch-ic.com/download/file?id=65";
    public const string PageUrl = "https://www.wch-ic.com/downloads/CH341SER_EXE.html";
    public const string RequiredSignerOrganisation = "Nanjing Qinheng Microelectronics";
    public const long MaxDownloadBytes = 50L * 1024 * 1024;
    public const string InstallerFileName = "CH341SER.exe";
    /// <summary>The download fails if no bytes arrive for this long.</summary>
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(30);

    private const string OrganisationOid = "2.5.4.10";

    private readonly HttpClient _http;
    private readonly ISignatureVerifier _verifier;
    private readonly IElevatedLauncher _launcher;
    private readonly Func<string> _tempFolder;
    private readonly bool _isWindows;
    private readonly TimeSpan _idleTimeout;

    public WchDriverInstaller(HttpClient http, ISignatureVerifier verifier, IElevatedLauncher launcher,
        Func<string> tempFolder, bool isWindows, TimeSpan? idleTimeout = null)
    {
        _idleTimeout = idleTimeout ?? DefaultIdleTimeout;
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

        string? dir = null;
        FileStream? hold = null;
        try
        {
            string path;
            try
            {
                dir = Path.Combine(_tempFolder(), "PsaScan-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, InstallerFileName);
                await DownloadAsync(path, progress, ct).ConfigureAwait(false);

                // Keep a read-only handle that refuses writers/deleters until the installer has exited.
                hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                // The user pressed Cancel while downloading.
                return new InstallResult(InstallOutcome.Cancelled, "Install cancelled.");
            }
            catch (Exception)
            {
                // No internet, proxy, HTTP error, non-HTTPS, too big, disk error or stalled (no bytes for the idle timeout).
                return new InstallResult(InstallOutcome.DownloadFailed,
                    $"Couldn't download the driver from WCH. You can get it yourself from {PageUrl}.");
            }

            if (!IsSignedByWch(path))
                return new InstallResult(InstallOutcome.BadSignature,
                    "The downloaded file wasn't signed by WCH, so PSA Scan didn't run it. "
                    + $"Get the driver yourself from {PageUrl}.");

            // Last point where cancelling counts.
            if (ct.IsCancellationRequested)
                return new InstallResult(InstallOutcome.Cancelled, "Install cancelled.");

            try
            {
                // Not cancellable once started: wait until the user closes WCH's installer.
                // The exit code isn't documented by WCH; the caller re-checks the adapter afterwards.
                await _launcher.RunElevatedAndWaitAsync(path, CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The user said No at the admin prompt.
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
            hold?.Dispose();
            if (dir != null) TryDeleteFolder(dir);
        }
    }

    private bool IsSignedByWch(string path)
    {
        try
        {
            var check = _verifier.Verify(path);
            return check.Valid && IsWchOrganisation(check.SignerSubject);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// True when the subject has exactly one O= attribute and it equals or starts with
    /// "Nanjing Qinheng Microelectronics" (case-insensitive). CN/OU text is ignored.
    /// </summary>
    internal static bool IsWchOrganisation(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return false;
        try
        {
            var dn = new X500DistinguishedName(subject);
            var orgs = new List<string>();
            foreach (var rdn in dn.EnumerateRelativeDistinguishedNames())
            {
                if (rdn.HasMultipleElements) return false; // unusual; refuse rather than guess
                if (rdn.GetSingleElementType().Value == OrganisationOid)
                    orgs.Add(rdn.GetSingleElementValue() ?? "");
            }

            return orgs.Count == 1
                   && orgs[0].Trim().StartsWith(RequiredSignerOrganisation, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task DownloadAsync(string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DownloadUrl);
        HttpResponseMessage response;
        using (var headersIdle = Idle(ct))
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headersIdle.Token)
                .WaitAsync(headersIdle.Token).ConfigureAwait(false);
        using var _ = response;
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
        while (true)
        {
            // A fresh idle timer for every read: the download fails only if a single read waits that long.
            // WaitAsync also covers a stream that ignores its token.
            int read;
            using (var idle = Idle(ct))
                read = await source.ReadAsync(buffer, idle.Token).AsTask().WaitAsync(idle.Token).ConfigureAwait(false);
            if (read == 0) break;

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

    /// <summary>Cancelled by <paramref name="ct"/> or after <see cref="_idleTimeout"/> with nothing received.</summary>
    private CancellationTokenSource Idle(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_idleTimeout);
        return cts;
    }

    private static void TryDeleteFolder(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { /* best effort; it's in the temp folder */ }
    }
}

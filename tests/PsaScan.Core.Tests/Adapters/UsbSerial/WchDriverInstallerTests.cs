using System.ComponentModel;
using System.Net;
using FluentAssertions;
using PsaScan.Core.Adapters.UsbSerial;

namespace PsaScan.Core.Tests.Adapters.UsbSerial;

public sealed class WchDriverInstallerTests : IDisposable
{
    private const string Wch = "CN=Nanjing Qinheng Microelectronics Co., Ltd., O=Nanjing Qinheng Microelectronics Co., Ltd., C=CN";
    private static readonly byte[] Payload = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "psa-wch-tests-" + Guid.NewGuid().ToString("N"));

    public WchDriverInstallerTests() => Directory.CreateDirectory(_temp);

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch { /* best effort */ }
    }

    private WchDriverInstaller Make(FakeHandler handler, FakeVerifier verifier, FakeLauncher launcher, bool isWindows = true) =>
        new(new HttpClient(handler), verifier, launcher, () => _temp, isWindows);

    private void TempShouldBeEmpty() => Directory.GetFiles(_temp).Should().BeEmpty();

    [Fact]
    public async Task Good_signature_runs_installer_and_deletes_file()
    {
        var handler = FakeHandler.Ok(Payload);
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));
        var launcher = new FakeLauncher();

        var result = await Make(handler, verifier, launcher).InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.Installed);
        result.Message.Should().Be("Driver installed. Unplug the adapter and plug it back in.");
        handler.RequestedUri.Should().Be(new Uri(WchDriverInstaller.DownloadUrl));
        verifier.CheckedPath.Should().Be(launcher.LaunchedPath);
        Path.GetFileName(launcher.LaunchedPath).Should().MatchRegex(@"^PsaScan-CH341SER-[0-9a-fA-F-]{32,36}\.exe$");
        Path.GetDirectoryName(launcher.LaunchedPath).Should().Be(_temp);
        launcher.ContentAtLaunch.Should().Equal(Payload);
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Wrong_signer_refused_and_deleted()
    {
        var launcher = new FakeLauncher();
        var result = await Make(FakeHandler.Ok(Payload),
                new FakeVerifier(new SignatureCheck(true, "CN=Someone Else Ltd", null)), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.BadSignature);
        result.Message.Should().Be("The downloaded file wasn't signed by WCH, so PSA Scan didn't run it. "
                                   + "Get the driver yourself from " + WchDriverInstaller.PageUrl + ".");
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Missing_signer_subject_refused()
    {
        var launcher = new FakeLauncher();
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, null, null)), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.BadSignature);
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Invalid_signature_refused()
    {
        var launcher = new FakeLauncher();
        var result = await Make(FakeHandler.Ok(Payload),
                new FakeVerifier(new SignatureCheck(false, Wch, "TRUST_E_BAD_DIGEST")), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.BadSignature);
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Verifier_throwing_is_refused_not_crash()
    {
        var launcher = new FakeLauncher();
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new InvalidOperationException("boom")), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.BadSignature);
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Download_error_deletes_partial_file()
    {
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));
        var launcher = new FakeLauncher();
        var handler = new FakeHandler(_ => FakeHandler.Response(new FailingStream(Payload, failAfter: 40_000), Payload.Length));

        var result = await Make(handler, verifier, launcher).InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        result.Message.Should().Be("Couldn't download the driver from WCH. You can get it yourself from "
                                   + WchDriverInstaller.PageUrl + ".");
        verifier.CheckedPath.Should().BeNull();
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task No_internet_is_download_failed()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("No such host is known."));
        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), new FakeLauncher())
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        result.Message.Should().Contain(WchDriverInstaller.PageUrl);
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Http_error_status_is_download_failed()
    {
        var handler = new FakeHandler(req => new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req });
        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), new FakeLauncher())
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Redirect_to_plain_http_is_refused()
    {
        var handler = new FakeHandler(_ =>
        {
            var r = FakeHandler.Response(new MemoryStream(Payload), Payload.Length);
            r.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://evil.example/CH341SER.EXE");
            return r;
        });
        var launcher = new FakeLauncher();
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));

        var result = await Make(handler, verifier, launcher).InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        verifier.CheckedPath.Should().BeNull();
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Too_big_declared_length_is_refused()
    {
        var handler = new FakeHandler(_ => FakeHandler.Response(new MemoryStream(Payload), WchDriverInstaller.MaxDownloadBytes + 1));
        var launcher = new FakeLauncher();

        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Too_big_stream_without_length_is_refused()
    {
        // No Content-Length; the body keeps going past the cap.
        var handler = new FakeHandler(_ => FakeHandler.Response(new EndlessStream(), length: null));
        var launcher = new FakeLauncher();

        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Cancel_during_download_deletes_file()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHandler(_ => FakeHandler.Response(
            new FailingStream(Payload, failAfter: 30_000, onFail: cts.Cancel), Payload.Length));
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));
        var launcher = new FakeLauncher();

        var result = await Make(handler, verifier, launcher).InstallAsync(null, cts.Token);

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        result.Message.Should().Contain(WchDriverInstaller.PageUrl);
        verifier.CheckedPath.Should().BeNull();
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Uac_declined_is_cancelled_not_error()
    {
        var launcher = new FakeLauncher { Throw = new OperationCanceledException("UAC declined") };
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.Cancelled);
        result.Message.Should().Be("Install cancelled.");
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Other_launch_failure_is_launch_failed()
    {
        var launcher = new FakeLauncher { Throw = new Win32Exception(2, "The system cannot find the file specified") };
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.LaunchFailed);
        result.Message.Should().Be("Couldn't start the driver installer: The system cannot find the file specified.");
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Not_windows_returns_NotWindows_without_download()
    {
        var handler = FakeHandler.Ok(Payload);
        var launcher = new FakeLauncher();
        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher, isWindows: false)
            .InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.NotWindows);
        result.Message.Should().Be("Driver install is only needed on Windows.");
        handler.RequestedUri.Should().BeNull();
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Progress_reported()
    {
        var progress = new RecordingProgress();
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, Wch, null)), new FakeLauncher())
            .InstallAsync(progress, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.Installed);
        progress.Values.Should().NotBeEmpty();
        progress.Values.Should().BeInAscendingOrder();
        progress.Values.Should().OnlyContain(v => v >= 0 && v <= 1);
        progress.Values.Last().Should().Be(1.0);
    }

    [Fact]
    public void Urls_are_exact()
    {
        WchDriverInstaller.DownloadUrl.Should().Be("https://www.wch-ic.com/download/file?id=65");
        WchDriverInstaller.PageUrl.Should().Be("https://www.wch-ic.com/downloads/CH341SER_EXE.html");
    }

    // ---------- real Authenticode (runs on Windows CI only) ----------

    [Fact]
    public void Authenticode_unsigned_file_invalid_and_system_file_valid()
    {
        if (!OperatingSystem.IsWindows()) return;

        var unsigned = Path.Combine(_temp, "unsigned.exe");
        File.WriteAllBytes(unsigned, Payload);
        var verifier = new AuthenticodeVerifier();

        verifier.Verify(unsigned).Valid.Should().BeFalse();

        // notepad.exe is catalogue-signed on some Windows builds; fall back to files that carry an embedded signature.
        var candidates = new[] { "notepad.exe", "WindowsPowerShell\\v1.0\\powershell.exe", "cmd.exe" }
            .Select(f => Path.Combine(Environment.SystemDirectory, f))
            .Where(File.Exists)
            .Select(f => verifier.Verify(f))
            .ToList();
        candidates.Should().Contain(c => c.Valid && c.SignerSubject != null && c.SignerSubject.Contains("Microsoft"));
    }

    [Fact]
    public void Authenticode_off_windows_is_invalid()
    {
        if (OperatingSystem.IsWindows()) return;

        var file = Path.Combine(_temp, "x.exe");
        File.WriteAllBytes(file, Payload);
        var check = new AuthenticodeVerifier().Verify(file);

        check.Valid.Should().BeFalse();
        check.Error.Should().Be("not Windows");
    }

    // ---------- fakes ----------

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? RequestedUri { get; private set; }

        public static FakeHandler Ok(byte[] body) => new(_ => Response(new MemoryStream(body), body.Length));

        public static HttpResponseMessage Response(Stream body, long? length)
        {
            var content = new StreamContent(body);
            content.Headers.ContentLength = length;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestedUri = request.RequestUri;
            var r = respond(request);
            r.RequestMessage ??= request;
            return Task.FromResult(r);
        }
    }

    private sealed class FakeVerifier : ISignatureVerifier
    {
        private readonly SignatureCheck? _answer;
        private readonly Exception? _throw;
        public FakeVerifier(SignatureCheck answer) => _answer = answer;
        public FakeVerifier(Exception toThrow) => _throw = toThrow;
        public string? CheckedPath { get; private set; }

        public SignatureCheck Verify(string filePath)
        {
            CheckedPath = filePath;
            if (_throw != null) throw _throw;
            return _answer!;
        }
    }

    private sealed class FakeLauncher : IElevatedLauncher
    {
        public Exception? Throw { get; init; }
        public string? LaunchedPath { get; private set; }
        public byte[]? ContentAtLaunch { get; private set; }

        public Task<int> RunElevatedAndWaitAsync(string exePath, CancellationToken ct)
        {
            LaunchedPath = exePath;
            ContentAtLaunch = File.ReadAllBytes(exePath);
            if (Throw != null) throw Throw;
            return Task.FromResult(0);
        }
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = new();
        public void Report(double value) => Values.Add(value);
    }

    /// <summary>Serves bytes, then throws IOException (or runs onFail and throws if cancelled) after failAfter bytes.</summary>
    private sealed class FailingStream(byte[] data, int failAfter, Action? onFail = null) : Stream
    {
        private int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= failAfter)
            {
                if (onFail != null) { onFail(); throw new OperationCanceledException(); }
                throw new IOException("The connection was reset.");
            }
            var n = Math.Min(Math.Min(count, 8192), failAfter - _pos);
            Array.Copy(data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => count; // zero-filled, forever
    }
}

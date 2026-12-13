using System.ComponentModel;
using System.Net;
using FluentAssertions;
using PsaScan.Core.Adapters.UsbSerial;

namespace PsaScan.Core.Tests.Adapters.UsbSerial;

public sealed class WchDriverInstallerTests : IDisposable
{
    // Format as X509Certificate.Subject gives it: values with commas are quoted.
    private const string Wch = "CN=\"Nanjing Qinheng Microelectronics Co., Ltd.\", O=\"Nanjing Qinheng Microelectronics Co., Ltd.\", L=Nanjing, S=Jiangsu, C=CN";
    private static readonly byte[] Payload = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();

    private readonly string _temp = Path.Combine(Path.GetTempPath(), "psa-wch-tests-" + Guid.NewGuid().ToString("N"));

    public WchDriverInstallerTests() => Directory.CreateDirectory(_temp);

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch { /* best effort */ }
    }

    private WchDriverInstaller Make(FakeHandler handler, FakeVerifier verifier, FakeLauncher launcher, bool isWindows = true,
        TimeSpan? idleTimeout = null) =>
        new(new HttpClient(handler), verifier, launcher, () => _temp, isWindows, idleTimeout);

    private void TempShouldBeEmpty() => Directory.GetFileSystemEntries(_temp).Should().BeEmpty();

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
        Path.GetFileName(launcher.LaunchedPath).Should().Be("CH341SER.exe");
        var dir = Path.GetDirectoryName(launcher.LaunchedPath)!;
        Path.GetFileName(dir).Should().MatchRegex("^PsaScan-[0-9a-f]{32}$");
        Path.GetDirectoryName(dir).Should().Be(_temp);
        launcher.FilesInFolderAtLaunch.Should().Equal("CH341SER.exe"); // nothing else beside the installer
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
    public async Task Cancel_during_download_is_cancelled_and_deletes_file()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHandler(_ => FakeHandler.Response(
            new FailingStream(Payload, failAfter: 30_000, onFail: cts.Cancel), Payload.Length));
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));
        var launcher = new FakeLauncher();

        var result = await Make(handler, verifier, launcher).InstallAsync(null, cts.Token);

        result.Outcome.Should().Be(InstallOutcome.Cancelled);
        result.Message.Should().Be("Install cancelled.");
        verifier.CheckedPath.Should().BeNull();
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public void Default_idle_timeout_is_30_seconds()
    {
        WchDriverInstaller.DefaultIdleTimeout.Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Stalled_body_is_download_failed_after_idle_timeout()
    {
        // Some bytes arrive, then nothing more: the connection is open but stalled.
        var handler = new FakeHandler(_ => FakeHandler.Response(new StalledStream(Payload, stallAfter: 20_000), Payload.Length));
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));
        var launcher = new FakeLauncher();
        var started = DateTime.UtcNow;

        var result = await Make(handler, verifier, launcher, idleTimeout: TimeSpan.FromMilliseconds(300))
            .InstallAsync(null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        result.Message.Should().Contain(WchDriverInstaller.PageUrl);
        (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(5));
        verifier.CheckedPath.Should().BeNull();
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task No_response_headers_is_download_failed_after_idle_timeout()
    {
        var installer = new WchDriverInstaller(new HttpClient(new SilentHandler()), new FakeVerifier(new SignatureCheck(true, Wch, null)),
            new FakeLauncher(), () => _temp, isWindows: true, idleTimeout: TimeSpan.FromMilliseconds(300));

        var result = await installer.InstallAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        result.Outcome.Should().Be(InstallOutcome.DownloadFailed);
        TempShouldBeEmpty();
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        }
    }

    [Fact]
    public async Task Slow_but_steady_body_is_not_cut_off()
    {
        // Every read waits a little, but less than the idle timeout: the whole download takes longer than the timeout.
        var handler = new FakeHandler(_ => FakeHandler.Response(new SlowStream(Payload, delay: TimeSpan.FromMilliseconds(60)), Payload.Length));

        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), new FakeLauncher(),
                idleTimeout: TimeSpan.FromMilliseconds(400))
            .InstallAsync(null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(20));

        result.Outcome.Should().Be(InstallOutcome.Installed);
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Cancel_while_body_stalled_is_cancelled_promptly()
    {
        using var cts = new CancellationTokenSource();
        var stream = new StalledStream(Payload, stallAfter: 20_000) { OnStall = () => cts.CancelAfter(50) };
        var handler = new FakeHandler(_ => FakeHandler.Response(stream, Payload.Length));
        var launcher = new FakeLauncher();

        var result = await Make(handler, new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher)
            .InstallAsync(null, cts.Token)
            .WaitAsync(TimeSpan.FromSeconds(10));

        result.Outcome.Should().Be(InstallOutcome.Cancelled);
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

    [Fact]
    public async Task File_cannot_be_rewritten_during_verify_and_launch()
    {
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null));
        var launcher = new FakeLauncher();

        var result = await Make(FakeHandler.Ok(Payload), verifier, launcher).InstallAsync(null, CancellationToken.None);

        result.Outcome.Should().Be(InstallOutcome.Installed);
        verifier.WriteBlocked.Should().BeTrue();
        launcher.WriteBlocked.Should().BeTrue();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Cancel_while_installer_running_waits_for_it_and_reports_installed()
    {
        using var cts = new CancellationTokenSource();
        var launcher = new FakeLauncher { OnRun = cts.Cancel };

        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, Wch, null)), launcher)
            .InstallAsync(null, cts.Token);

        result.Outcome.Should().Be(InstallOutcome.Installed);
        launcher.TokenCouldCancel.Should().BeFalse();
        launcher.FileExistedAtEnd.Should().BeTrue();
        TempShouldBeEmpty();
    }

    [Fact]
    public async Task Cancel_during_verify_is_cancelled_and_installer_not_run()
    {
        using var cts = new CancellationTokenSource();
        var verifier = new FakeVerifier(new SignatureCheck(true, Wch, null)) { OnVerify = cts.Cancel };
        var launcher = new FakeLauncher();

        var result = await Make(FakeHandler.Ok(Payload), verifier, launcher).InstallAsync(null, cts.Token);

        result.Outcome.Should().Be(InstallOutcome.Cancelled);
        result.Message.Should().Be("Install cancelled.");
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    [Theory]
    [InlineData("CN=\"Nanjing Qinheng Microelectronics Co., Ltd.\", O=\"Nanjing Qinheng Microelectronics Co., Ltd.\", C=CN")]
    [InlineData("CN=WCH, O=\"NANJING QINHENG MICROELECTRONICS CO., LTD.\", C=CN")]
    [InlineData("O=Nanjing Qinheng Microelectronics")]
    public async Task Signer_organisation_match_passes(string subject)
    {
        WchDriverInstaller.IsWchOrganisation(subject).Should().BeTrue();
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, subject, null)), new FakeLauncher())
            .InstallAsync(null, CancellationToken.None);
        result.Outcome.Should().Be(InstallOutcome.Installed);
    }

    [Theory]
    [InlineData("CN=\"Nanjing Qinheng Microelectronics Co., Ltd.\", O=Evil Corp, C=CN")]         // CN-only spoof
    [InlineData("CN=\"Nanjing Qinheng Microelectronics Co., Ltd.\", C=CN")]                       // no O at all
    [InlineData("CN=Evil, OU=Nanjing Qinheng Microelectronics, O=Evil Corp, C=CN")]                // OU spoof
    [InlineData("CN=Evil, O=Not Nanjing Qinheng Microelectronics Ltd, C=CN")]                      // O contains, doesn't start
    [InlineData("CN=Evil, O=Evil Corp, O=Nanjing Qinheng Microelectronics, C=CN")]                 // two O values
    [InlineData("not a distinguished name")]
    [InlineData("")]
    public async Task Signer_organisation_mismatch_refused(string subject)
    {
        WchDriverInstaller.IsWchOrganisation(subject).Should().BeFalse();
        var launcher = new FakeLauncher();
        var result = await Make(FakeHandler.Ok(Payload), new FakeVerifier(new SignatureCheck(true, subject, null)), launcher)
            .InstallAsync(null, CancellationToken.None);
        result.Outcome.Should().Be(InstallOutcome.BadSignature);
        launcher.LaunchedPath.Should().BeNull();
        TempShouldBeEmpty();
    }

    // ---------- real Authenticode (runs on Windows CI only) ----------

    [Fact]
    public void Authenticode_unsigned_file_invalid_and_embedded_signed_file_valid()
    {
        if (!OperatingSystem.IsWindows()) return;

        var unsigned = Path.Combine(_temp, "unsigned.exe");
        File.WriteAllBytes(unsigned, Payload);
        var verifier = new AuthenticodeVerifier();

        verifier.Verify(unsigned).Valid.Should().BeFalse();

        // Windows system files are often catalogue-signed (no embedded signature), so use a file that always carries
        // one: the .NET runtime's System.Private.CoreLib.dll, Authenticode-signed by Microsoft.
        var coreLib = typeof(object).Assembly.Location;
        File.Exists(coreLib).Should().BeTrue();
        var check = verifier.Verify(coreLib);
        check.Valid.Should().BeTrue(check.Error);
        check.SignerSubject.Should().Contain("Microsoft");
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
        public Action? OnVerify { get; init; }
        public bool WriteBlocked { get; private set; }

        public SignatureCheck Verify(string filePath)
        {
            CheckedPath = filePath;
            File.ReadAllBytes(filePath); // a real verifier reads the file; must work while PSA Scan holds it
            WriteBlocked = IsWriteBlocked(filePath);
            OnVerify?.Invoke();
            if (_throw != null) throw _throw;
            return _answer!;
        }
    }

    private sealed class FakeLauncher : IElevatedLauncher
    {
        public Exception? Throw { get; init; }
        public Action? OnRun { get; init; }
        public string? LaunchedPath { get; private set; }
        public byte[]? ContentAtLaunch { get; private set; }
        public string[]? FilesInFolderAtLaunch { get; private set; }
        public bool WriteBlocked { get; private set; }
        public bool TokenCouldCancel { get; private set; }
        public bool FileExistedAtEnd { get; private set; }

        public Task<int> RunElevatedAndWaitAsync(string exePath, CancellationToken ct)
        {
            LaunchedPath = exePath;
            TokenCouldCancel = ct.CanBeCanceled;
            ContentAtLaunch = File.ReadAllBytes(exePath);
            FilesInFolderAtLaunch = Directory.GetFileSystemEntries(Path.GetDirectoryName(exePath)!)
                .Select(Path.GetFileName).ToArray()!;
            WriteBlocked = IsWriteBlocked(exePath);
            if (Throw != null) throw Throw;
            OnRun?.Invoke(); // e.g. the user cancels while WCH's window is open
            ct.ThrowIfCancellationRequested();
            FileExistedAtEnd = File.Exists(exePath);
            return Task.FromResult(0);
        }
    }

    /// <summary>True if another writer is refused (PSA Scan's held handle denies write sharing).</summary>
    private static bool IsWriteBlocked(string path)
    {
        try
        {
            using var w = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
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

    /// <summary>Serves bytes up to stallAfter, then every read waits until its token is cancelled (an open but silent connection).</summary>
    private sealed class StalledStream(byte[] data, int stallAfter) : Stream
    {
        private int _pos;
        public Action? OnStall { get; init; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_pos >= stallAfter)
            {
                OnStall?.Invoke();
                await Task.Delay(Timeout.Infinite, ct);
            }
            var n = Math.Min(Math.Min(buffer.Length, 8192), stallAfter - _pos);
            data.AsMemory(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    }

    /// <summary>Serves all bytes, small chunks, waiting <paramref name="delay"/> before each one.</summary>
    private sealed class SlowStream(byte[] data, TimeSpan delay) : Stream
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
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_pos >= data.Length) return 0;
            await Task.Delay(delay, ct);
            var n = Math.Min(Math.Min(buffer.Length, 10_000), data.Length - _pos);
            data.AsMemory(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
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

using System.Diagnostics;

namespace PsaScan.Core.Transport.Elm327;

/// <summary>Talks to a cheap ELM327 OBD dongle over any <see cref="IByteStream"/>.</summary>
public sealed class Elm327Channel : IDiagnosticChannel
{
    private static readonly string[] InitCommands = { "ATE0", "ATL0", "ATS1", "ATH0", "ATCAF1", "ATSP6", "ATAT1" };
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PendingLimit = TimeSpan.FromMilliseconds(5000);
    private static readonly TimeSpan ResyncWait = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ReadMargin = TimeSpan.FromMilliseconds(500);

    private readonly IByteStream _stream;
    private readonly TimeSpan _resetDelay;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ushort? _lastRequestId;
    private ushort? _lastResponseId;
    private string? _lastAtst;
    private bool _needsResync;
    private bool _lost;
    private bool _gotNoData;

    /// <param name="stream">The link to the adapter.</param>
    /// <param name="resetDelay">How long to wait after ATZ (default 1500 ms); tests pass zero.</param>
    public Elm327Channel(IByteStream stream, TimeSpan? resetDelay = null)
    {
        _stream = stream;
        _resetDelay = resetDelay ?? TimeSpan.FromMilliseconds(1500);
    }

    public string? AdapterVersion { get; private set; }
    public bool IsOpen { get; private set; }

    /// <summary>
    /// False once the adapter has rejected one of ATFCSH/ATFCSD/ATFCSM1 this session; the channel then leaves the
    /// adapter's default flow control in place and stops sending those commands (reading still works).
    /// </summary>
    public bool CustomFlowControlSupported { get; private set; } = true;
    public string Description => AdapterVersion is null ? "ELM327" : $"ELM327 ({AdapterVersion})";

    public async Task OpenAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stream.OpenAsync(ct).ConfigureAwait(false);

            await WriteAsync("ATZ\r", ct).ConfigureAwait(false);
            if (_resetDelay > TimeSpan.Zero) await Task.Delay(_resetDelay, ct).ConfigureAwait(false);
            var banner = await ReadAsync("ATZ", CommandTimeout, ct).ConfigureAwait(false);
            if (banner.Length == 0) throw new AdapterException("The adapter gave no reply to ATZ.");

            foreach (var cmd in InitCommands)
            {
                var reply = await ExchangeAsync(cmd, CommandTimeout, ct).ConfigureAwait(false);
                if (!reply.Contains("OK", StringComparison.OrdinalIgnoreCase))
                    throw new AdapterException($"The adapter rejected {cmd}: it replied \"{reply}\".");
            }

            var version = await ExchangeAsync("ATI", CommandTimeout, ct).ConfigureAwait(false);
            AdapterVersion = version.Split('\r', '\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
            _lastRequestId = _lastResponseId = null;
            _lastAtst = null;
            CustomFlowControlSupported = true;
            _lost = false;
            IsOpen = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Sends a raw AT command and returns the trimmed reply (used by the reliability test).</summary>
    public async Task<string> SendCommandAsync(string at, CancellationToken ct)
    {
        EnsureOpen();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // A raw command may change the headers or timeout, so forget what we cached.
            _lastRequestId = _lastResponseId = null;
            _lastAtst = null;
            return await RunGuarded(() => ExchangeAsync(at, CommandTimeout, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
    {
        EnsureOpen();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await RunGuarded(() => SendCoreAsync(requestId, responseId, request, timeout, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<byte[]> SendCoreAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
    {
        if (_lastRequestId != requestId || _lastResponseId != responseId)
        {
            await SetupAsync($"ATSH {requestId:X3}", ct).ConfigureAwait(false);
            await SetupAsync($"ATCRA {responseId:X3}", ct).ConfigureAwait(false);
            if (CustomFlowControlSupported)
            {
                // Some clones reject these; reading still works with the adapter's default flow control.
                foreach (var fc in new[] { $"ATFCSH {requestId:X3}", "ATFCSD 30 00 00", "ATFCSM1" })
                {
                    if (!await TrySetupAsync(fc, ct).ConfigureAwait(false))
                    {
                        CustomFlowControlSupported = false;
                        break;
                    }
                }
            }
            _lastRequestId = requestId;
            _lastResponseId = responseId;
        }

        var atst = $"ATST {Math.Max(1, Math.Min(255, (int)(timeout.TotalMilliseconds / 4))):X2}";
        if (atst != _lastAtst)
        {
            await SetupAsync(atst, ct).ConfigureAwait(false);
            _lastAtst = atst;
        }

        await WriteAsync(Convert.ToHexString(request) + "\r", ct).ConfigureAwait(false);
        var reply = await ReadReplyAsync(timeout + ReadMargin, ct).ConfigureAwait(false);

        var clock = Stopwatch.StartNew();
        while (reply is byte[] { Length: 3 } p && p[0] == 0x7F && p[2] == 0x78)
        {
            var remaining = PendingLimit - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
                throw new NoResponseException("The module kept saying \"please wait\" and never finished.");
            reply = await ReadReplyAsync(remaining, ct).ConfigureAwait(false);
        }
        return reply;
    }

    private async Task<byte[]> ReadReplyAsync(TimeSpan timeout, CancellationToken ct)
    {
        string raw;
        try
        {
            raw = await _stream.ReadUntilPromptAsync(timeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new NoResponseException("The module did not answer in time.", ex);
        }
        return ElmResponseParser.Parse(raw) switch
        {
            ElmData d => d.Payload,
            ElmNoData => throw NoData(),
            ElmError e => throw new AdapterException(e.Text),
            _ => throw new AdapterException("Unreadable reply.")
        };
    }

    private Task WriteAsync(string text, CancellationToken ct)
    {
        _stream.DiscardPendingInput();
        return _stream.WriteAsync(text, ct);
    }

    /// <summary>
    /// After a timeout or cancellation a late reply (and its prompt) may still arrive. Wait briefly for it and
    /// throw it away. A bare CR is NOT sent: an ELM repeats the previous command on a bare CR.
    /// </summary>
    private async Task ResyncAsync(CancellationToken ct)
    {
        _stream.DiscardPendingInput();
        try
        {
            await _stream.ReadUntilPromptAsync(ResyncWait, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
        _stream.DiscardPendingInput();
        _needsResync = false;
    }

    private async Task SetupAsync(string command, CancellationToken ct)
    {
        var reply = await ExchangeAsync(command, CommandTimeout, ct).ConfigureAwait(false);
        if (!reply.Contains("OK", StringComparison.OrdinalIgnoreCase))
            throw new AdapterException($"The adapter rejected {command}: it replied \"{reply}\".");
    }

    private async Task<bool> TrySetupAsync(string command, CancellationToken ct)
    {
        var reply = await ExchangeAsync(command, CommandTimeout, ct).ConfigureAwait(false);
        return reply.Contains("OK", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string> ExchangeAsync(string command, TimeSpan timeout, CancellationToken ct)
    {
        await WriteAsync(command + "\r", ct).ConfigureAwait(false);
        return await ReadAsync(command, timeout, ct).ConfigureAwait(false);
    }

    private async Task<string> ReadAsync(string command, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            return (await _stream.ReadUntilPromptAsync(timeout, ct).ConfigureAwait(false)).Trim();
        }
        catch (TimeoutException ex)
        {
            throw new NoResponseException($"The adapter did not answer {command}.", ex);
        }
    }

    private async Task<T> RunGuarded<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            if (_needsResync) await ResyncAsync(ct).ConfigureAwait(false);
            _gotNoData = false;
            return await action().ConfigureAwait(false);
        }
        catch (AdapterDisconnectedException)
        {
            IsOpen = false;
            _lost = true;
            throw;
        }
        catch (NoResponseException) when (_gotNoData)
        {
            // NO DATA ends with its own prompt, which we have read: nothing late can arrive, so no resync.
            throw;
        }
        catch (Exception ex) when (ex is NoResponseException or OperationCanceledException)
        {
            _needsResync = true;
            throw;
        }
    }

    private void EnsureOpen()
    {
        if (IsOpen) return;
        if (_lost) throw new AdapterDisconnectedException("The connection to the adapter was lost. Reconnect to continue.");
        throw new InvalidOperationException("The adapter is not open. Call OpenAsync first.");
    }

    private NoResponseException NoData()
    {
        _gotNoData = true;
        return new NoResponseException("The module did not answer (NO DATA).");
    }

    public async ValueTask DisposeAsync()
    {
        IsOpen = false;
        await _stream.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}

using PsaScan.Core.Transport;

namespace PsaScan.Core.Tests.Fakes;

/// <summary>Test fake: returns scripted replies (or throws scripted exceptions) in order and records every write.</summary>
public sealed class ScriptedByteStream : IByteStream
{
    private readonly Queue<object> _script = new();

    public List<string> Writes { get; } = new();
    public bool Opened { get; private set; }
    public bool Disposed { get; private set; }
    public List<TimeSpan> ReadTimeouts { get; } = new();

    public ScriptedByteStream Reply(string text) { _script.Enqueue(text); return this; }
    public ScriptedByteStream Throw(Exception ex) { _script.Enqueue(ex); return this; }

    /// <summary>Scripts the nine init replies: ATZ banner, six OKs plus ATE0, then the ATI version.</summary>
    public ScriptedByteStream InitOk(string version = "ELM327 v1.5")
    {
        Reply("\r\rELM327 v1.5\r\r");
        for (var i = 0; i < 7; i++) Reply("OK\r\r");   // ATE0 ATL0 ATS1 ATH0 ATCAF1 ATSP6 ATAT1
        Reply(version + "\r\r");
        return this;
    }

    public int DiscardCount { get; private set; }
    public void DiscardPendingInput() => DiscardCount++;

    public Task OpenAsync(CancellationToken ct) { Opened = true; return Task.CompletedTask; }

    public Task WriteAsync(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Writes.Add(text);
        return Task.CompletedTask;
    }

    public Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ReadTimeouts.Add(timeout);
        if (_script.Count == 0) throw new TimeoutException("Nothing scripted.");
        var next = _script.Dequeue();
        if (next is Exception ex) throw ex;
        return Task.FromResult((string)next);
    }

    public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
}

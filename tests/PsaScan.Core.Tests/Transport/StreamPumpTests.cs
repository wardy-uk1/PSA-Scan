using FluentAssertions;
using PsaScan.Core.Transport;

namespace PsaScan.Core.Tests.Transport;

public class StreamPumpTests
{
    /// <summary>A stream whose reads are fed by the test and ignore cancellation, like a Windows serial port.</summary>
    private sealed class FeedStream : Stream
    {
        private readonly System.Threading.Channels.Channel<byte[]> _chunks = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        public void Feed(string text) => _chunks.Writer.TryWrite(System.Text.Encoding.ASCII.GetBytes(text));
        public void End() => _chunks.Writer.TryComplete();
        public void Break() => _chunks.Writer.TryComplete(new IOException("unplugged"));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            // Deliberately ignores ct.
            if (!await _chunks.Reader.WaitToReadAsync().ConfigureAwait(false)) return 0;
            var chunk = await _chunks.Reader.ReadAsync().ConfigureAwait(false);
            chunk.CopyTo(buffer);
            return chunk.Length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task SilentStream_TimesOut_EvenIfStreamIgnoresCancellation()
    {
        await using var pump = new StreamPump(new FeedStream());
        var task = pump.ReadUntilPromptAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None);
        var done = await Task.WhenAny(task, Task.Delay(3000));
        Assert.Same(task, done);
        await Assert.ThrowsAsync<TimeoutException>(() => task);
    }

    [Fact]
    public async Task Cancellation_Throws_EvenIfStreamIgnoresCancellation()
    {
        await using var pump = new StreamPump(new FeedStream());
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pump.ReadUntilPromptAsync(TimeSpan.FromSeconds(10), cts.Token));
    }

    [Fact]
    public async Task DataSplitAcrossPrompt_IsAssembled_AndTrailingTextKept()
    {
        var feed = new FeedStream();
        await using var pump = new StreamPump(feed);
        var task = pump.ReadUntilPromptAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        feed.Feed("59 02");
        await Task.Delay(30);
        feed.Feed(" FF\r\r");
        await Task.Delay(30);
        feed.Feed(">NEXT");
        Assert.Equal("59 02 FF\r\r", await task);

        feed.Feed("\r>");
        Assert.Equal("NEXT\r", await pump.ReadUntilPromptAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
    }

    [Fact]
    public async Task Discard_DropsBufferedText()
    {
        var feed = new FeedStream();
        await using var pump = new StreamPump(feed);
        feed.Feed("late reply\r>");
        // Wait until the pump has actually buffered the late reply (no timing guess).
        SpinWait.SpinUntil(() => pump.BufferedCount == "late reply\r>".Length, 2000).Should().BeTrue();
        pump.Discard();
        pump.BufferedCount.Should().Be(0);
        feed.Feed("fresh\r>");
        Assert.Equal("fresh\r", await pump.ReadUntilPromptAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
    }

    [Fact]
    public async Task StreamClosed_ThrowsAdapterDisconnected()
    {
        var feed = new FeedStream();
        await using var pump = new StreamPump(feed);
        feed.End();
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => pump.ReadUntilPromptAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
    }

    [Fact]
    public async Task StreamIoError_ThrowsAdapterDisconnected()
    {
        var feed = new FeedStream();
        await using var pump = new StreamPump(feed);
        feed.Break();
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() => pump.ReadUntilPromptAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
    }
}

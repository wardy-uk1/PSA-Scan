using PsaScan.Core.Transport;

namespace PsaScan.Core.Tests.Transport;

public class StreamHelperTests
{
    /// <summary>A stream whose writes fail with the given exception, like a stuck serial port.</summary>
    private sealed class FailingWriteStream : Stream
    {
        private readonly Exception _error;
        public FailingWriteStream(Exception error) => _error = error;
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => throw _error;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw _error;
    }

    [Fact]
    public async Task SerialWriteTimeout_IsTreatedAsDisconnect()
    {
        var ex = await Assert.ThrowsAsync<AdapterDisconnectedException>(() =>
            StreamHelper.WriteAsync(new FailingWriteStream(new TimeoutException("The write timed out.")), "ATI\r",
                CancellationToken.None, writeTimeoutIsDisconnect: true));
        Assert.IsType<TimeoutException>(ex.InnerException);
    }

    [Fact]
    public async Task IoError_IsTreatedAsDisconnect()
    {
        await Assert.ThrowsAsync<AdapterDisconnectedException>(() =>
            StreamHelper.WriteAsync(new FailingWriteStream(new IOException("gone")), "ATI\r", CancellationToken.None));
    }
}

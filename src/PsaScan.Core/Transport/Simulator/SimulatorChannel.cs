using PsaScan.Core.Logging;

namespace PsaScan.Core.Transport.Simulator;

/// <summary>Replays a recorded <see cref="TrafficLog"/> instead of talking to a car.</summary>
public sealed class SimulatorChannel : IDiagnosticChannel
{
    private readonly Dictionary<(ushort Id, string Data), byte[]> _answers = new();

    public SimulatorChannel(TrafficLog recording)
    {
        var entries = recording.Entries
            .Where(e => e.Direction is TrafficDirection.Request or TrafficDirection.Response)
            .ToList();
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Direction != TrafficDirection.Request) continue;
            if (i + 1 >= entries.Count || entries[i + 1].Direction != TrafficDirection.Response) continue;
            _answers.TryAdd(Key(entries[i].CanId, entries[i].Data), entries[i + 1].Data);
        }
    }

    public string Description => "Simulator";
    public bool IsOpen { get; private set; }

    public Task OpenAsync(CancellationToken ct)
    {
        IsOpen = true;
        return Task.CompletedTask;
    }

    public Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct)
    {
        if (!IsOpen) throw new InvalidOperationException("The simulator channel is not open.");
        ct.ThrowIfCancellationRequested();
        if (_answers.TryGetValue(Key(requestId, request), out var data))
            return Task.FromResult((byte[])data.Clone());
        throw new NoResponseException($"No recorded response for request {requestId:X3}: {Convert.ToHexString(request)}");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static (ushort, string) Key(ushort id, byte[] data) => (id, Convert.ToHexString(data));
}

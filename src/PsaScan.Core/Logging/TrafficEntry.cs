namespace PsaScan.Core.Logging;

public enum TrafficDirection { Request, Response, Info, Error }

/// <summary>One line of diagnostic traffic. Data is the raw message bytes.</summary>
public record TrafficEntry(DateTimeOffset Time, TrafficDirection Direction, ushort CanId, byte[] Data, string? Note);

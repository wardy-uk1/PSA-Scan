using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PsaScan.Core.Logging;

/// <summary>Thread-safe, append-only record of diagnostic traffic that can be saved as JSON.</summary>
public class TrafficLog
{
    private static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    private readonly object _gate = new();
    private readonly List<TrafficEntry> _entries = new();

    public event Action<TrafficEntry>? EntryAdded;

    /// <summary>A copy of the entries at the time of the call.</summary>
    public IReadOnlyList<TrafficEntry> Entries
    {
        get { lock (_gate) return _entries.ToArray(); }
    }

    public void Add(TrafficEntry e)
    {
        lock (_gate) _entries.Add(e);
        EntryAdded?.Invoke(e);
    }

    public string ToJson() => JsonSerializer.Serialize(Entries, JsonOptions);

    public static TrafficLog FromJson(string json)
    {
        var log = new TrafficLog();
        foreach (var e in JsonSerializer.Deserialize<List<TrafficEntry>>(json, JsonOptions) ?? new())
            log.Add(e);
        return log;
    }

    public void SaveTo(string path) => File.WriteAllText(path, ToJson());

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions { WriteIndented = true };
        o.Converters.Add(new JsonStringEnumConverter());
        o.Converters.Add(new HexBytesConverter());
        o.Converters.Add(new CanIdConverter());
        return o;
    }

    private sealed class HexBytesConverter : JsonConverter<byte[]>
    {
        public override byte[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var s = reader.GetString() ?? "";
            return s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(h => byte.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                .ToArray();
        }

        public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options) =>
            writer.WriteStringValue(string.Join(' ', value.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))));
    }

    private sealed class CanIdConverter : JsonConverter<ushort>
    {
        public override ushort Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ushort.Parse(reader.GetString() ?? "0", NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        public override void Write(Utf8JsonWriter writer, ushort value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("X3", CultureInfo.InvariantCulture));
    }
}

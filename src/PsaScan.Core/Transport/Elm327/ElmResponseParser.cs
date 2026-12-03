using System.Text;
using System.Text.RegularExpressions;

namespace PsaScan.Core.Transport.Elm327;

public abstract record ElmReply;
public sealed record ElmData(byte[] Payload) : ElmReply;
public sealed record ElmNoData : ElmReply;
public sealed record ElmError(string Text) : ElmReply;

/// <summary>Turns the raw text of an ELM327 reply into a payload, tolerant of cheap clones. Never throws.</summary>
public static class ElmResponseParser
{
    private static readonly string[] ErrorMarkers =
        { "CAN ERROR", "BUFFER FULL", "STOPPED", "UNABLE TO CONNECT", "ERROR" };

    private static readonly Regex LengthLine = new("^[0-9A-F]{3}$", RegexOptions.Compiled);
    private static readonly Regex IndexedLine = new("^[0-9A-F]:", RegexOptions.Compiled);

    public static ElmReply Parse(string? raw)
    {
        try
        {
            return ParseCore(raw ?? "");
        }
        catch (Exception ex)
        {
            return new ElmError($"Unreadable reply: {Shorten(raw)} ({ex.Message})");
        }
    }

    private static ElmReply ParseCore(string raw)
    {
        var lines = new List<string>();
        foreach (var part in raw.Split('\r', '\n'))
        {
            var line = part.Trim().ToUpperInvariant();
            if (line.StartsWith("SEARCHING...")) line = line["SEARCHING...".Length..].Trim();
            if (line.StartsWith("BUS INIT:"))
            {
                if (line.Contains("ERROR")) return new ElmError(line);
                line = line.EndsWith("OK") ? "" : line["BUS INIT:".Length..].Trim();
            }
            if (line.Length > 0) lines.Add(line);
        }

        foreach (var line in lines)
        {
            if (line.Contains("NO DATA")) return new ElmNoData();
            if (line == "?") return new ElmError("?");
            foreach (var marker in ErrorMarkers)
                if (line.Contains(marker)) return new ElmError(line);
        }

        if (lines.Count == 0) return new ElmError("Unreadable reply: (empty)");

        // A "response pending" line can arrive in the same read as the real answer; drop it then.
        var answerLines = lines.Where(l => !IsPendingLine(l)).ToList();
        if (answerLines.Count > 0 && answerLines.Count < lines.Count) lines = answerLines;

        // ATCAF1 + ATH0 multi-frame: a length line, then "0: ..", "1: .." lines.
        int? declaredLength = null;
        var dataLines = lines;
        if (lines.Count > 1 && LengthLine.IsMatch(lines[0].Replace(" ", "")) && !lines[0].Contains(' ') && IndexedLine.IsMatch(lines[1]))
        {
            declaredLength = Convert.ToInt32(lines[0], 16);
            dataLines = lines.GetRange(1, lines.Count - 1);
        }

        // R6: several plain lines are separate CAN messages, not one payload.
        if (!lines.Any(l => IndexedLine.IsMatch(l)) && lines.Count > 1)
        {
            byte[]? chosen = null;
            byte[]? pending = null;
            foreach (var line in lines)
            {
                var h = line.Replace(" ", "");
                if (h.Length == 0 || h.Length % 2 != 0 || !h.All(Uri.IsHexDigit))
                    return new ElmError($"Unreadable reply: {Shorten(raw)}");
                var b = Convert.FromHexString(h);
                if (b.Length == 3 && b[0] == 0x7F && b[2] == 0x78) pending = b;
                else chosen = b;
            }
            return new ElmData(chosen ?? pending!);
        }

        var hex = new StringBuilder();
        foreach (var line in dataLines)
        {
            var text = IndexedLine.IsMatch(line) ? line[2..] : line;
            hex.Append(text.Replace(" ", ""));
        }

        var s = hex.ToString();
        if (s.Length == 0 || s.Length % 2 != 0 || !s.All(Uri.IsHexDigit))
            return new ElmError($"Unreadable reply: {Shorten(raw)}");

        var bytes = Convert.FromHexString(s);
        if (declaredLength is int n)
        {
            if (bytes.Length < n) return new ElmError($"Incomplete multi-frame reply: got {bytes.Length} of {n} bytes");
            if (n < bytes.Length) bytes = bytes[..n];
        }
        return new ElmData(bytes);
    }

    private static bool IsPendingLine(string line)
    {
        var h = line.Replace(" ", "");
        return h.Length == 6 && h.StartsWith("7F") && h.EndsWith("78") && h.All(Uri.IsHexDigit);
    }

    private static string Shorten(string? raw)
    {
        var t = (raw ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return t.Length > 80 ? t[..80] + "..." : t;
    }
}

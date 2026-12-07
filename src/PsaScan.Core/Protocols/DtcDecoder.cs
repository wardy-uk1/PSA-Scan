namespace PsaScan.Core.Protocols;

public static class DtcDecoder
{
    internal static string Hex(byte[] data) =>
        data.Length == 0 ? "(empty)" : string.Join(" ", data.Select(b => b.ToString("X2")));

    public static string FormatCode(byte hi, byte lo)
    {
        char letter = "PCBU"[hi >> 6];
        int digit = (hi >> 4) & 0x3;
        return $"{letter}{digit}{hi & 0x0F:X1}{lo:X2}";
    }

    /// <summary>UDS 19 02 response: 59 02 mask, then 4-byte records (hi lo failureType status).</summary>
    public static IReadOnlyList<Dtc> DecodeUds(byte[] response)
    {
        if (response.Length < 3 || response[0] != 0x59 || response[1] != 0x02 || (response.Length - 3) % 4 != 0)
            throw new UnexpectedResponseException($"Malformed UDS fault list: {Hex(response)}");

        var list = new List<Dtc>();
        for (int i = 3; i < response.Length; i += 4)
        {
            byte status = response[i + 3];
            if (status == 0) continue;
            list.Add(new Dtc(FormatCode(response[i], response[i + 1]), response[i + 2], status,
                Hex(response[i..(i + 4)]), DtcKind.Uds));
        }
        return list;
    }

    /// <summary>KWP 17 FF 00 request, 57 response: 57 count, then 3-byte records (hi lo status).
    /// ASSUMPTION: current = status bit 0x40; to be confirmed against a real capture (Task 12).</summary>
    public static IReadOnlyList<Dtc> DecodeKwp(byte[] response)
    {
        if (response.Length < 2 || response[0] != 0x57 || (response.Length - 2) % 3 != 0 || response[1] != (response.Length - 2) / 3)
            throw new UnexpectedResponseException($"Malformed KWP fault list: {Hex(response)}");

        var list = new List<Dtc>();
        for (int i = 2; i < response.Length; i += 3)
            list.Add(new Dtc(FormatCode(response[i], response[i + 1]), null, response[i + 2],
                Hex(response[i..(i + 3)]), DtcKind.Kwp));
        return list;
    }
}

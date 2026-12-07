using System.Text;
using PsaScan.Core.Transport;

namespace PsaScan.Core.Vehicle;

/// <summary>Reads the vehicle identification number over standard OBD service 09, PID 02.</summary>
public static class VinReader
{
    private const ushort RequestId = 0x7E0;
    private const ushort ResponseId = 0x7E8;
    private const int VinLength = 17;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(1000);

    /// <summary>Returns the VIN, or null if the car did not give a usable one.</summary>
    public static async Task<string?> ReadAsync(IDiagnosticChannel ch, CancellationToken ct)
    {
        byte[] reply;
        try
        {
            reply = await ch.SendAsync(RequestId, ResponseId, new byte[] { 0x09, 0x02 }, Timeout, ct);
        }
        catch (NoResponseException)
        {
            return null;
        }

        if (reply.Length < 3 + VinLength || reply[0] != 0x49 || reply[1] != 0x02 || reply[2] != 0x01)
            return null;

        var vin = Encoding.ASCII.GetString(reply, 3, VinLength);
        return IsValid(vin) ? vin : null;
    }

    /// <summary>True for exactly 17 upper-case letters or digits, excluding I, O and Q.</summary>
    public static bool IsValid(string vin)
    {
        if (vin is null || vin.Length != VinLength) return false;
        foreach (var c in vin)
        {
            var ok = (c is >= 'A' and <= 'Z' or >= '0' and <= '9') && c is not ('I' or 'O' or 'Q');
            if (!ok) return false;
        }
        return true;
    }
}

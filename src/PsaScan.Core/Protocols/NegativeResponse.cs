namespace PsaScan.Core.Protocols;

/// <summary>The module answered 7F (negative response) to a request.</summary>
public class NegativeResponseException : Exception
{
    public NegativeResponseException(byte service, byte code)
        : base($"Module rejected request 0x{service:X2}: {MeaningOf(code)} (0x{code:X2})")
    {
        Service = service;
        Code = code;
    }

    public byte Service { get; }
    public byte Code { get; }
    public string Meaning => MeaningOf(Code);

    private static string MeaningOf(byte code) => code switch
    {
        0x10 => "General reject",
        0x11 => "Service not supported",
        0x12 => "Sub-function not supported",
        0x13 => "Wrong length",
        0x22 => "Conditions not correct",
        0x31 => "Out of range",
        0x33 => "Security access denied",
        0x7E or 0x7F => "Not supported in this session",
        _ => $"Unknown (0x{code:X2})",
    };
}

/// <summary>The reply was not what the request called for (wrong service, empty, malformed).</summary>
public class UnexpectedResponseException : Exception
{
    public UnexpectedResponseException(string message) : base(message) { }
}

public static class NegativeResponse
{
    public static void ThrowIfNegative(byte[] response, byte requestedService)
    {
        if (response.Length == 0)
            throw new UnexpectedResponseException($"Empty response to request 0x{requestedService:X2}");

        if (response[0] == 0x7F)
        {
            if (response.Length < 3)
                throw new UnexpectedResponseException(
                    $"Truncated negative response to request 0x{requestedService:X2}: {DtcDecoder.Hex(response)}");
            throw new NegativeResponseException(response[1], response[2]);
        }

        if (response[0] != (byte)(requestedService + 0x40))
            throw new UnexpectedResponseException(
                $"Unexpected response to request 0x{requestedService:X2}: {DtcDecoder.Hex(response)}");
    }
}

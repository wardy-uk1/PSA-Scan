using PsaScan.Core.Transport;
using PsaScan.Core.Transport.Elm327;
using PsaScan.Core.Transport.Simulator;

namespace PsaScan.Core.Adapters;

/// <summary>Decides whether writing to modules is allowed on a connection.</summary>
public static class WriteGate
{
    public static bool IsWriteAllowed(IDiagnosticChannel ch, ReliabilityReport? report)
    {
        var channel = ch;
        while (channel is LoggingChannel logging) channel = logging.Inner;

        return channel switch
        {
            SimulatorChannel => true,
            Elm327Channel elm => report?.Passed == true && ReferenceEquals(report.TestedChannel, elm),
            _ => false
        };
    }
}

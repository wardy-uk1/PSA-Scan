using PsaScan.Core.Adapters.UsbSerial;

namespace PsaScan.Core.Tests.Fakes;

/// <summary>Answers commands from a table keyed by "file args"; unknown commands are NotFound.</summary>
public sealed class FakeCommandRunner : ICommandRunner
{
    private readonly Dictionary<string, Func<CommandResult>> _answers = new();
    public List<(string File, string Args, TimeSpan Timeout)> Calls { get; } = new();

    public FakeCommandRunner Answer(string file, string args, string stdout, int exitCode = 0)
    {
        _answers[$"{file} {args}"] = () => new CommandResult(exitCode, stdout, "", false, false);
        return this;
    }

    public FakeCommandRunner TimesOut(string file, string args)
    {
        _answers[$"{file} {args}"] = () => new CommandResult(-1, "", "", true, false);
        return this;
    }

    public FakeCommandRunner Throws(string file, string args, Exception ex)
    {
        _answers[$"{file} {args}"] = () => throw ex;
        return this;
    }

    public Task<CommandResult> RunAsync(string file, string args, TimeSpan timeout, CancellationToken ct)
    {
        Calls.Add((file, args, timeout));
        return _answers.TryGetValue($"{file} {args}", out var answer)
            ? Task.FromResult(answer())
            : Task.FromResult(new CommandResult(-1, "", "", false, true));
    }
}

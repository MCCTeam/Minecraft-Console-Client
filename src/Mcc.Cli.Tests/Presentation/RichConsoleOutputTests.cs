using System.Diagnostics;
using Mcc.Cli.Presentation;
using Mcc.Cli.Tests.Fakes;
using Xunit;

namespace Mcc.Cli.Tests.Presentation;

/// <summary>
/// ConsoleInteractive asks the terminal for the cursor position twice per write, and some terminals take a quarter of a second to answer each time.
/// A line written while the REPL runs must not make its caller, often the session loop, wait for that.
/// </summary>
[Collection("console-io")]
public sealed class RichConsoleOutputTests
{
    private static readonly TimeSpan TerminalDelay = TimeSpan.FromMilliseconds(600);

    [Fact]
    public async Task A_slow_terminal_does_not_hold_up_the_writer()
    {
        using var terminal = new FakeTerminal();
        terminal.WhenAsked("line 0", () => Thread.Sleep(TerminalDelay));

        (TimeSpan elapsed, _) = await terminal.RunInReplAsync(() =>
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 20; i++)
                RichConsole.WriteLine($"line {i}");
            return Task.FromResult(Stopwatch.GetElapsedTime(start));
        });

        Assert.True(elapsed < TerminalDelay / 2, $"The writes took {elapsed}.");
    }

    [Fact]
    public async Task Every_line_is_on_screen_in_order_when_the_repl_ends()
    {
        using var terminal = new FakeTerminal();
        terminal.WhenAsked("line 0", () => Thread.Sleep(TerminalDelay));
        string[] lines = [.. Enumerable.Range(0, 20).Select(i => $"line {i}")];

        await terminal.RunInReplAsync(async () =>
        {
            foreach (string line in lines)
            {
                RichConsole.WriteLine(line);
                await Task.Delay(5);
            }

            return true;
        });

        RichConsole.WriteLine("after the repl");

        string[] shown = [.. terminal.Output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("line ", StringComparison.Ordinal) || l == "after the repl")];
        Assert.Equal([.. lines, "after the repl"], shown);
    }
}

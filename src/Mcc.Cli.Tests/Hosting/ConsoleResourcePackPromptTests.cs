using DMCBK.Core;
using Mcc.Cli.Hosting.Classic;
using Mcc.Cli.Tests.Fakes;
using Xunit;

namespace Mcc.Cli.Tests.Hosting;

/// <summary>A server's resource-pack offer against the real REPL reader thread, which used to take the answer.</summary>
[Collection("console-io")]
public sealed class ConsoleResourcePackPromptTests
{
    private const string Url = "https://packs.example.test/pack.zip";

    private static readonly ResourcePackPromptRequest Offer = new(Guid.NewGuid(), Url, string.Empty, Required: false, PromptText: null);

    [Theory]
    [InlineData("yes\n", true)]
    [InlineData("no\n", false)]
    public async Task Offer_WhileTheReplRuns_GetsTheAnswer(string answer, bool expected)
    {
        using var terminal = new FakeTerminal();
        terminal.AnswerWhenAsked(Url, answer);

        (bool accepted, List<string> commands) = await terminal.RunInReplAsync(
            async () => await new ConsoleResourcePackPrompt().PromptAsync(Offer, CancellationToken.None));

        Assert.Equal(expected, accepted);
        Assert.Equal(["start", "after"], commands);
    }

    [Fact]
    public async Task Offer_DoesNotTakeWhatWasTypedBeforeIt()
    {
        // The offer interrupts, so neither the submitted line nor the half-written one was meant for it.
        using var terminal = new FakeTerminal();
        terminal.AnswerWhenAsked(Url, "yes\n");

        (bool accepted, List<string> commands) = await terminal.RunInReplAsync(
            async () =>
            {
                await terminal.WaitUntilReadAsync();
                return await new ConsoleResourcePackPrompt().PromptAsync(Offer, CancellationToken.None);
            },
            typedWithCommand: "hello\nhalf a mess");

        Assert.True(accepted);
        Assert.Equal(["start", "hello", "after"], commands);
    }

    [Fact]
    public async Task Offer_WithoutAnAnswer_IsDeclinedInTime()
    {
        using var terminal = new FakeTerminal();

        bool accepted = await new ConsoleResourcePackPrompt(TimeSpan.FromMilliseconds(100))
            .PromptAsync(Offer, CancellationToken.None)
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(accepted);
    }
}

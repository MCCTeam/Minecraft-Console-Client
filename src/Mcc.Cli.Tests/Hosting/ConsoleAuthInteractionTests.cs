using Mcc.Cli.Hosting.Classic;
using Mcc.Cli.Localization;
using Mcc.Cli.Presentation;
using Mcc.Cli.Tests.Fakes;
using Umpk.Auth;
using Xunit;

namespace Mcc.Cli.Tests.Hosting;

/// <summary>
/// The sign-in prompts against the real REPL reader thread (issue 3262).
/// Both used to read the keyboard at once, so the REPL took part of the password, kept it in its history and ran it as a command.
/// Each answer is supplied while its question is printed and then left there for a moment, which gives a competing reader every chance to take it.
/// </summary>
[Collection("console-io")]
public sealed class ConsoleAuthInteractionTests
{
    private const string Username = "alice@example.test";
    private const string Password = "Inv3nted-Pa55!word";

    private static ConsoleAuthInteraction Interaction => new(ConsoleColorDepth.Disable);

    [Fact]
    public async Task Yggdrasil_WhileTheReplRuns_GetsBothAnswersIntact()
    {
        using var terminal = new FakeTerminal();
        terminal.AnswerWhenAsked(Strings.YggdrasilUsernamePrompt, Username + "\n");
        terminal.AnswerWhenAsked(Strings.YggdrasilPasswordPrompt, Password + "\n");

        (YggdrasilCredentials credentials, List<string> commands) = await terminal.RunInReplAsync(
            () => Interaction.GetYggdrasilCredentialsAsync(CancellationToken.None));

        Assert.Equal(Username, credentials.Username);
        Assert.Equal(Password, credentials.Password);
        Assert.Equal(["start", "after"], commands);
        Assert.DoesNotContain(Password, terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Yggdrasil_PastedWithTheCommand_IsNotRunAsCommands()
    {
        using var terminal = new FakeTerminal();

        (YggdrasilCredentials credentials, List<string> commands) = await terminal.RunInReplAsync(
            async () =>
            {
                await terminal.WaitUntilReadAsync();
                return await Interaction.GetYggdrasilCredentialsAsync(CancellationToken.None);
            },
            typedWithCommand: $"{Username}\n{Password}\n");

        Assert.Equal(Username, credentials.Username);
        Assert.Equal(Password, credentials.Password);
        Assert.Equal(["start", "after"], commands);
        Assert.DoesNotContain(Password, terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowserCode_WhileTheReplRuns_GetsTheWholeCode()
    {
        using var terminal = new FakeTerminal();
        terminal.AnswerWhenAsked(Strings.BrowserCodePrompt, " M.C123_invented \n");

        (string code, List<string> commands) = await terminal.RunInReplAsync(
            () => Interaction.GetBrowserAuthCodeAsync(new Uri("https://login.example.test/"), CancellationToken.None));

        Assert.Equal("M.C123_invented", code);
        Assert.Equal(["start", "after"], commands);
    }

    [Fact]
    public async Task Yggdrasil_BeforeTheRepl_ReadsRedirectedInput()
    {
        using var terminal = new FakeTerminal();
        terminal.Type($"{Username}\n{Password}\n");

        YggdrasilCredentials credentials = await Interaction.GetYggdrasilCredentialsAsync(CancellationToken.None);

        Assert.Equal(Username, credentials.Username);
        Assert.Equal(Password, credentials.Password);
    }

    [Fact]
    public async Task Cancelled_ThrowsInsteadOfSubmittingAnEmptyPassword_AndTheReplReadsAgain()
    {
        using var terminal = new FakeTerminal();
        using var cancellation = new CancellationTokenSource();
        terminal.AnswerWhenAsked(Strings.YggdrasilUsernamePrompt, Username + "\n");
        terminal.WhenAsked(Strings.YggdrasilPasswordPrompt, cancellation.Cancel);

        (bool cancelled, List<string> commands) = await terminal.RunInReplAsync(async () =>
        {
            try
            {
                await Interaction.GetYggdrasilCredentialsAsync(cancellation.Token);
                return false;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
        });

        Assert.True(cancelled);
        Assert.Equal(["start", "after"], commands);
    }
}

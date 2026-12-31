using Mcc.Cli.Localization;
using Mcc.Cli.Presentation;
using Mcc.Cli.Startup;
using Umpk.Auth;
using Umpk.Text;

namespace Mcc.Cli.Hosting.Classic;

/// <summary>
/// The classic-console implementation of UMPK's <see cref="IAuthInteraction"/>: it prints the device code and URL, prints the browser sign-in URL and reads the pasted redirect code, and prompts for Yggdrasil credentials.
/// All user-facing text flows through <see cref="Strings"/>.
/// <para>
/// Every line goes through <see cref="HostConsole"/>, never raw <see cref="Console"/>.
/// A raw write while the rich reader owns the terminal skips <c>ConsoleWriter</c>'s input-area handling, so the live <c>"> "</c> prompt is left on screen and the output lands after it on the same line (<c>"> [MCC] To sign in, ..."</c>), and the line never reaches the suggestion popup's recent-message ring, drifting every later restore.
/// Answers are read through <see cref="ConsolePrompt"/>, because a sign-in can start at any time: during startup, before the REPL reads the keyboard, or from <c>/connect</c> and reconnects, while it does.
/// Prompts are full lines (the answer goes on the next line, the same shape <see cref="GuidedLogin"/> already uses) because the writer only writes whole lines.
/// </para>
/// </summary>
internal sealed class ConsoleAuthInteraction(ConsoleColorDepth colorDepth) : IAuthInteraction
{
    public Task ShowDeviceCodeAsync(DeviceCodePrompt prompt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        // The code is the one thing the user has to copy out of this line and type somewhere else, and it used to sit in the middle of a sentence in the same colour as the rest of it.
        // Yellow makes it findable in a console that is also printing connect logs around it.
        HostConsole.WriteLine(Strings.Host(Strings.DeviceCode(
            Ansi.Colorize(prompt.UserCode, TextColor.Yellow, colorDepth),
            prompt.VerificationUri.ToString())));
        return Task.CompletedTask;
    }

    public async Task<string> GetBrowserAuthCodeAsync(Uri signInUrl, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signInUrl);
        HostConsole.WriteLine(Strings.Host(Strings.BrowserSignIn(signInUrl.ToString())));
        using ConsolePrompt prompt = await ConsolePrompt.OpenAsync(expected: true, ct).ConfigureAwait(false);
        string code = await prompt.AskAsync(Strings.Host(Strings.BrowserCodePrompt), secret: false, ct).ConfigureAwait(false);
        return code.Trim();
    }

    public async Task<YggdrasilCredentials> GetYggdrasilCredentialsAsync(CancellationToken ct)
    {
        // One prompt for both answers, so the keyboard does not go back to the REPL between them.
        using ConsolePrompt prompt = await ConsolePrompt.OpenAsync(expected: true, ct).ConfigureAwait(false);
        string username = await prompt.AskAsync(Strings.Host(Strings.YggdrasilUsernamePrompt), secret: false, ct).ConfigureAwait(false);
        string password = await prompt.AskAsync(Strings.Host(Strings.YggdrasilPasswordPrompt), secret: true, ct).ConfigureAwait(false);
        return new YggdrasilCredentials(username.Trim(), password);
    }
}

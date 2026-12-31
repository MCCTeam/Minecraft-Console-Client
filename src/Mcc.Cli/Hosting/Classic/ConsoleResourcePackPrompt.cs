using Mcc.Cli.Localization;
using Mcc.Cli.Presentation;
using DMCBK.Core;

namespace Mcc.Cli.Hosting.Classic;

/// <summary>
/// The classic-console answer to <see cref="IResourcePackPrompt"/>: prints the server's offer through <see cref="HostConsole"/> (the only path that repaints the input area) and reads the answer through <see cref="ConsolePrompt"/>, because an offer usually arrives while the REPL reads the keyboard.
/// Answered yes/y accepts; anything else, including an empty line or no answer in time, declines.
/// </summary>
internal sealed class ConsoleResourcePackPrompt(TimeSpan? timeout = null) : IResourcePackPrompt
{
    // DMCBK declines the pack after the same time but does not cancel the question, which would then take the next line the user types.
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    public async ValueTask<bool> PromptAsync(ResourcePackPromptRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? DefaultTimeout);
        try
        {
            using ConsolePrompt prompt = await ConsolePrompt.OpenAsync(expected: false, limit.Token).ConfigureAwait(false);
            string question = Strings.Host(Strings.ResourcePackQuestion(request.Url, request.Required));
            return IsYes(await prompt.AskAsync(question, secret: false, limit.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    internal static bool IsYes(string? line)
        => line is not null
            && (line.Trim().Equals("y", StringComparison.OrdinalIgnoreCase)
                || line.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase));
}

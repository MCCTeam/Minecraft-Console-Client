namespace Mcc.Cli.Presentation;

/// <summary>
/// Exclusive use of the keyboard for one or more questions, before the REPL starts or while it runs.
/// <para>
/// The REPL's reader thread is stopped for as long as this is open and resumes on disposal, so every keystroke has exactly one reader.
/// Ask related questions through one instance: the keyboard then never changes hands between them, and a user who pastes both answers at once loses nothing.
/// </para>
/// <para>
/// An answer never reaches the REPL's line channel, its input history, the suggestion popup or the session transcript.
/// </para>
/// </summary>
internal sealed class ConsolePrompt : IDisposable
{
    private static readonly TimeSpan KeyPollInterval = TimeSpan.FromMilliseconds(15);

    private readonly bool _expected;

    // Text typed into the REPL's input line before the question was asked; it starts the first answer.
    private string _typedAhead;

    private ConsolePrompt(bool expected, string typedAhead)
    {
        _expected = expected;
        _typedAhead = typedAhead;
    }

    /// <summary>Waits for any other prompt to finish, then takes the keyboard.</summary>
    /// <param name="expected">
    /// True for a question that follows from the user's own command, so lines typed after that command are its answers.
    /// False for one that interrupts, such as a server's offer: nothing typed before it was meant for it.
    /// </param>
    /// <param name="ct">Cancels the wait.</param>
    public static async Task<ConsolePrompt> OpenAsync(bool expected, CancellationToken ct)
        => new(expected, await RichConsole.TakeKeyboardAsync(expected, ct).ConfigureAwait(false));

    /// <summary>
    /// Prints <paramref name="question"/> and reads the answer, drawn as asterisks when <paramref name="secret"/> is set.
    /// Returns an empty string at end of input.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled before the answer was submitted.</exception>
    public async Task<string> AskAsync(string question, bool secret, CancellationToken ct)
    {
        HostConsole.WriteLine(question);

        if (_expected && RichConsole.TryTakeQueuedLine(out string? queued))
            return queued;

        // Redirected input has no keys to read, and no echo to mask.
        // The read itself cannot be cancelled, so cancellation abandons it.
        if (Console.IsInputRedirected)
            return await Task.Run(Console.ReadLine, ct).WaitAsync(ct).ConfigureAwait(false) ?? string.Empty;

        return await ReadKeysAsync(secret, ct).ConfigureAwait(false);
    }

    public void Dispose() => RichConsole.ReturnKeyboard();

    private async Task<string> ReadKeysAsync(bool secret, CancellationToken ct)
    {
        var editor = new PromptLineEditor(secret, _typedAhead);
        _typedAhead = string.Empty;

        try
        {
            RichConsole.DrawPromptRow(editor.Display);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (!Console.KeyAvailable)
                {
                    await Task.Delay(KeyPollInterval, ct).ConfigureAwait(false);
                    continue;
                }

                // A paste arrives as many keys at once; draw it once.
                bool submitted = false;
                while (!submitted && Console.KeyAvailable)
                    submitted = editor.Apply(Console.ReadKey(intercept: true));

                if (submitted)
                {
                    RichConsole.CommitPromptRow(editor.Display);
                    return editor.Text;
                }

                RichConsole.DrawPromptRow(editor.Display);
            }
        }
        finally
        {
            RichConsole.ErasePromptRow();
        }
    }
}

using Mcc.Cli.Hosting;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Threading.Channels;
using ConsoleInteractive;
using Mcc.Cli.Configuration;
using DMCBK.Core;
using DMCBK.Core.Commands;
using Wcwidth;

namespace Mcc.Cli.Presentation;

/// <summary>
/// The classic host's rich line editor, backed by the ConsoleInteractive submodule (the only place it may be referenced).
/// It drives input through <see cref="ConsoleReader"/> (history, cursor editing) and feeds the <see cref="ConsoleSuggestion"/> popup from BOTH the local internal-command tree (<see cref="CommandService.CompleteAsync(string, CancellationToken)"/>) and server command completion (<see cref="ChatApi.CompleteAsync"/>).
/// It is used only for a genuine interactive terminal; the file-input / BasicIO / redirected paths keep the plain reader so the harness contract is untouched.
/// </summary>
internal static class RichConsole
{
    private static int _suggestionGeneration;

    /// <summary>
    /// The live REPL's line channel, published while <see cref="RunAsync"/> is running so a command that has to ask a question can take the next line the user types.
    /// <para>
    /// It has to be this channel and not a second reader.
    /// <see cref="ConsoleReader"/> owns the keyboard while the REPL runs, except while a <see cref="ConsolePrompt"/> is open, and a <see cref="Console.ReadLine"/> beside it would race the read thread for keystrokes.
    /// While a command runs the REPL is inside <c>await processLine(...)</c>, so the channel is buffering and nobody else is reading from it.
    /// </para>
    /// </summary>
    private static ChannelReader<string>? _lines;

    // Held by the one ConsolePrompt that is open.
    private static readonly SemaphoreSlim PromptTurn = new(1, 1);

    // Guards the reader thread's start and stop, the two flags that decide which is due, and the history.
    private static readonly Lock ReaderGate = new();
    private static volatile bool _replRunning;
    private static bool _promptOpen;

    // The reader's own history is wiped when its thread stops and cannot be read back, so this copy restores it after a prompt.
    private static readonly List<string> History = [];
    private static int _historyLimit = 32;

    // True while the REPL awaits a command, which is when it is not reading the line channel itself.
    private static volatile bool _commandRunning;

    // Guards the prompt's input row, so a line written while the user types goes above the row instead of into it.
    // Always taken before ConsoleInteractive's own write lock, never after.
    private static readonly Lock RowGate = new();
    private static string? _promptRow;

    // ConsoleInteractive asks the terminal for the cursor position twice per write, and a terminal can take a quarter of a second to answer.
    // So the lines written while the REPL runs are drawn together and in the background: a chat line then does not hold up the session loop, and a long command output costs one write instead of one per line.
    private static readonly PendingLines Pending = new(DrawPending);

    /// <summary>True while the rich REPL is running and can hand over the next typed line.</summary>
    public static bool CanRequestLine => Volatile.Read(ref _lines) is not null;

    /// <summary>
    /// Reads the next line the user types, or an empty string when the REPL is not running.
    /// The caller has already printed whatever it is asking.
    /// </summary>
    public static async Task<string> RequestLineAsync(CancellationToken ct)
    {
        ChannelReader<string>? lines = Volatile.Read(ref _lines);
        if (lines is null)
            return string.Empty;

        try
        {
            return await lines.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Stops the REPL's reader thread, if it runs, so a <see cref="ConsolePrompt"/> is the only reader of the keyboard.
    /// Returns the unsent text that was on the input line, when it can be the start of an answer.
    /// </summary>
    /// <param name="expected">
    /// True when the user expects the question, so what they typed while the command ran belongs to it.
    /// Text typed for any other reason, a half-written chat message for one, goes to the history instead: ConsoleInteractive cannot put it back on the input line, but the Up key can.
    /// </param>
    internal static async Task<string> TakeKeyboardAsync(bool expected, CancellationToken ct)
    {
        await PromptTurn.WaitAsync(ct).ConfigureAwait(false);
        lock (ReaderGate)
        {
            _promptOpen = true;
            if (!_replRunning)
                return string.Empty;

            string typedAhead = ConsoleReader.GetBufferContent().Text.Replace("\0", string.Empty, StringComparison.Ordinal);
            StopReader();
            lock (RowGate)
            {
                // A completion still being computed for the command line must not open a popup over the prompt.
                Interlocked.Increment(ref _suggestionGeneration);
                ConsoleSuggestion.ClearSuggestions();
            }

            if (expected && _commandRunning)
                return typedAhead;

            Remember(typedAhead);
            return string.Empty;
        }
    }

    /// <summary>Ends the prompt and, when the REPL is still running, gives the keyboard back to its reader thread.</summary>
    internal static void ReturnKeyboard()
    {
        lock (ReaderGate)
        {
            _promptOpen = false;
            if (_replRunning)
            {
                foreach (string line in History)
                    ConsoleBuffer.AddToBackreadBuffer(PadWideCharacters(line));
                ConsoleReader.BeginReadThread();
            }
        }

        PromptTurn.Release();
    }

    /// <summary>
    /// Takes a line that was submitted while the command now asking a question was already running.
    /// Without this, a user who pastes a command and its answers together would have the answers, a password included, sent as chat afterwards.
    /// </summary>
    internal static bool TryTakeQueuedLine([NotNullWhen(true)] out string? line)
    {
        line = null;
        if (!_commandRunning || Volatile.Read(ref _lines) is not { } lines)
            return false;

        while (lines.TryRead(out line))
        {
            // The REPL ignores empty lines, so a doubled Enter after the command is not an answer either.
            if (line.Length == 0)
                continue;

            string answer = line;
            lock (ReaderGate)
                History.RemoveAll(entry => entry == answer);
            return true;
        }

        return false;
    }

    /// <summary>Draws the prompt's input row in place of the one on screen.</summary>
    internal static void DrawPromptRow(string display)
    {
        if (!EchoesInput)
            return;

        lock (RowGate)
        {
            DrawPending();
            string row = PromptLineEditor.Row(display, Console.BufferWidth);
            int stale = Math.Max(0, PromptLineEditor.Width(_promptRow ?? string.Empty) - PromptLineEditor.Width(row));
            Console.Write("\r" + row + new string(' ', stale) + new string('\b', stale));
            _promptRow = row;
        }
    }

    /// <summary>Clears the prompt's input row, if one is on screen.</summary>
    internal static void ErasePromptRow()
    {
        lock (RowGate)
        {
            if (_promptRow is not { } row)
                return;

            Console.Write("\r" + new string(' ', PromptLineEditor.Width(row)) + "\r");
            _promptRow = null;
        }
    }

    /// <summary>
    /// Turns the prompt's input row into an ordinary line of output.
    /// Written past <see cref="HostConsole.Transcript"/> on purpose: answers do not belong in the session log.
    /// </summary>
    internal static void CommitPromptRow(string display)
    {
        lock (RowGate)
        {
            DrawPending();
            ErasePromptRow();
            if (!EchoesInput)
                return;

            if (HostConsole.IsRich)
                ConsoleWriter.WriteLine("> " + display);
            else
                Console.WriteLine("> " + display);
        }
    }

    // The rules of ConsoleBuffer.AddToBackreadBuffer, so the copy matches the reader's own history.
    private static void Remember(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || (History.Count > 0 && History[^1] == line))
            return;

        History.Add(line);
        if (History.Count > _historyLimit)
            History.RemoveAt(0);
    }

    private static bool EchoesInput => ConsoleReader.DisplayUesrInput && !Console.IsOutputRedirected;

    private static void StopReader()
    {
        try
        {
            ConsoleReader.StopReadThread();
        }
        catch (IOException)
        {
            // The thread has ended by now; only the last step, blanking the input line, needs a terminal.
        }
    }

    // ConsoleBuffer marks the second cell of a wide character with a NUL.
    private static string PadWideCharacters(string line)
    {
        var padded = new StringBuilder(line.Length);
        foreach (char c in line)
        {
            padded.Append(c);
            if (UnicodeCalculator.GetWidth(c) == 2)
                padded.Append('\0');
        }

        return padded.ToString();
    }

    /// <summary>True when stdin and stdout are both a real terminal (so the key-listener reader is safe to use).</summary>
    public static bool IsSupported
    {
        get
        {
            try
            {
                return !Console.IsInputRedirected && !Console.IsOutputRedirected;
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Initializes the rich writer (Windows ANSI enable, VT100 passthrough for pre-rendered ANSI).
    /// Wires the two console.toml settings the submodule exposes directly: Display_Input (the ConsoleReader.DisplayUesrInput echo toggle) and History_Input_Records (the ConsoleBuffer backread limit), and the suggestion popup config: color on/off and depth, Use_Basic_Arrow, the max width/count, and the 7 suggestion colors applied to ConsoleSuggestion.
    /// <paramref name="colorDepth"/> is the already-resolved depth (NO_COLOR/redirect/MCC_FORCE_COLOR folded in), matching what <see cref="AnsiComponentRenderer"/> uses for the chat/log text this popup sits next to.
    /// </summary>
    public static void InitWriter(ConsoleHostConfig console, ConsoleColorDepth colorDepth)
    {
        ArgumentNullException.ThrowIfNull(console);

        ConsoleWriter.Init();
        // We hand ConsoleWriter fully-rendered ANSI strings; keep its own color pipeline out of the way.
        ConsoleWriter.UseVT100ColorCode = true;

        ConsoleReader.DisplayUesrInput = console.DisplayInput;
        _historyLimit = ConsoleBuffer.SetBackreadBufferLimit(console.HistoryInputRecords);

        // Legacy forces Enable_Color off when the color mode is "disable"; folded into colorDepth here since Disable is one of the depths ResolveColorDepth can already produce.
        bool suggestionColor = console.SuggestionsEnabled && colorDepth != ConsoleColorDepth.Disable;
        ConsoleSuggestion.EnableColor = suggestionColor;
        ConsoleSuggestion.Enable24bitColor = colorDepth == ConsoleColorDepth.Vt10024Bit;
        ConsoleSuggestion.UseBasicArrow = console.SuggestionUseBasicArrow;
        ConsoleSuggestion.SetMaxSuggestionLength(console.SuggestionMaxWidth);
        ConsoleSuggestion.SetMaxSuggestionCount(console.SuggestionMaxDisplayed);
        ConsoleSuggestion.SetColors(
            console.SuggestionTextColor,
            console.SuggestionTextBackgroundColor,
            console.SuggestionHighlightTextColor,
            console.SuggestionHighlightTextBackgroundColor,
            console.SuggestionTooltipColor,
            console.SuggestionHighlightTooltipColor,
            console.SuggestionArrowSymbolColor);
    }

    /// <summary>The console line sink for the rich path (interleaves cleanly with the live input line).</summary>
    public static void WriteLine(string line)
    {
        // Outside the REPL a Console.ReadLine may be waiting, which blocks the cursor query of a background write, and the process may be about to exit.
        if (_replRunning)
        {
            Pending.Add(line);
            return;
        }

        lock (RowGate)
        {
            DrawPending();
            DrawAbovePromptRow(line);
        }
    }

    private static void DrawPending()
    {
        lock (RowGate)
        {
            if (Pending.Take() is { } lines)
                DrawAbovePromptRow(lines);
        }
    }

    private static void DrawAbovePromptRow(string text)
    {
        string? row = _promptRow;
        ErasePromptRow();
        ConsoleWriter.WriteLine(text);
        RestorePromptRow(row);
    }

    // Puts back a row that ErasePromptRow took off the screen.
    private static void RestorePromptRow(string? row)
    {
        if (row is null)
            return;

        Console.Write(row);
        _promptRow = row;
    }

    /// <summary>
    /// Clears the screen in the one order ConsoleInteractive survives.
    /// A bare <see cref="Console.Clear"/>, which is what the clear command used to do, leaves two pieces of submodule state describing a screen that no longer exists, and both are user-visible:
    /// <list type="number">
    ///   <item><description>
    /// The popup's background ring (<c>DrawHelper.RecentMessageHandler</c>, ConsoleSuggestion.cs:705-717) still holds pre-clear lines.
    /// The popup reconstructs what it is covering from that ring rather than from the screen (:362) and replays it on close (:581-600), so the next popup paints cleared text back into its own rectangle.
    ///   </description></item>
    ///   <item><description>
    /// <c>ConsoleBuffer.RedrawInputArea</c> only writes the characters that differ from the line it last drew (ConsoleBuffer.cs:406-411).
    /// After a wipe the screen is blank but that cache still reads "&gt; ", so the comparison finds no difference, the branch at :413 moves the caret without writing, and the prompt never comes back.
    /// Note the legacy client has this same defect; matching it exactly would reproduce the bug, so this deliberately goes one better.
    ///   </description></item>
    /// </list>
    /// </summary>
    /// <param name="confirmation">Line written after the wipe; see <see cref="HostConsole.ClearScreen"/>.</param>
    public static void ClearScreen(string? confirmation = null)
    {
        if (Console.IsOutputRedirected)
        {
            TryRawClear();
            return;
        }

        lock (RowGate)
        {
            DrawPending();
            string? row = _promptRow;
            ErasePromptRow();
            ClearTerminal(confirmation);
            RestorePromptRow(row);
        }
    }

    private static void ClearTerminal(string? confirmation)
    {
        // 1. Tear the popup down while the screen it captured is still intact, so its replay writes real
        // content and InUse goes false.
        // Legacy clears after the wipe (ClassicConsoleBackend.cs:137-138), which only avoids a ghost row because a homed cursor drives every cursorTop negative and ClearSingleSuggestionPopup bails at ConsoleSuggestion.cs:582.
        // Ordering it first does not depend on that accident.
        ConsoleSuggestion.ClearSuggestions();

        // 2. Evict the background ring. The submodule exposes no flush and is read-only (AGENTS.md), so
        // writing MaxValueOfMaxSuggestionCount blank lines through ConsoleWriter is the only lever: it is exactly the number of slots, so no pre-clear line can survive to be replayed.
        // In one write, because each write waits for the terminal; the ring splits it into lines.
        // Before the wipe, so the blanks scroll away with everything else instead of landing on a cleared screen.
        ConsoleWriter.WriteLine(new string('\n', ConsoleSuggestion.MaxValueOfMaxSuggestionCount - 1));

        TryRawClear();

        // 3. One write through ConsoleWriter, the only public trigger for RedrawInputArea(RedrawAll: true)
        // (ConsoleWriter.cs:144-145), which is what repaints "> " and the caret.
        ConsoleWriter.WriteLine(confirmation ?? string.Empty);
    }

    /// <summary>The raw wipe, with the two failures a non-interactive or exotic terminal can raise.</summary>
    internal static void TryRawClear()
    {
        try
        {
            Console.Clear();
        }
        catch (IOException)
        {
            // Output is redirected (file-input/tests); nothing to clear.
        }
        catch (PlatformNotSupportedException)
        {
            // Legacy swallows this too (ConsoleIO.cs:203-215); the command only caught IOException.
        }
    }

    /// <summary>
    /// Runs the interactive read loop: each entered line is handed to <paramref name="processLine"/>; input changes recompute the suggestion popup, unless <paramref name="suggestionsEnabled"/> is false (the CommandSuggestion.Enable setting in console.toml), in which case the popup is never subscribed and so never renders.
    /// Stops on exit request or cancellation.
    /// </summary>
    public static async Task RunAsync(
        Client client, HostControl control, Func<string, Task> processLine, bool suggestionsEnabled, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(processLine);

        var lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = false, // a ConsolePrompt takes queued lines too
            SingleWriter = false,
        });

        void OnMessage(object? sender, string line)
        {
            // Not under ReaderGate: this runs on the reader thread, which a prompt joins while it holds that lock.
            // The reader is stopped before the history is used, and Join orders the two.
            Remember(line);
            lines.Writer.TryWrite(line);
        }

        void OnInputChange(object? sender, ConsoleReader.Buffer buffer) => RefreshSuggestions(client, buffer);

        ConsoleReader.MessageReceived += OnMessage;
        if (suggestionsEnabled)
            ConsoleReader.OnInputChange += OnInputChange;

        lock (ReaderGate)
        {
            History.Clear();
            _replRunning = true;
            if (!_promptOpen)
                ConsoleReader.BeginReadThread();
        }

        Volatile.Write(ref _lines, lines.Reader);

        try
        {
            while (!control.ExitRequested && !ct.IsCancellationRequested)
            {
                string line;
                try
                {
                    line = await lines.Reader.ReadAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (line.Length == 0)
                    continue;

                _commandRunning = true;
                try
                {
                    await processLine(line).ConfigureAwait(false);
                }
                finally
                {
                    _commandRunning = false;
                }
            }
        }
        finally
        {
            Volatile.Write(ref _lines, null);
            lock (ReaderGate)
            {
                _replRunning = false;
                if (!_promptOpen)
                    StopReader();
            }

            DrawPending();

            ConsoleReader.MessageReceived -= OnMessage;
            ConsoleReader.OnInputChange -= OnInputChange;
            ConsoleSuggestion.ClearSuggestions();
        }
    }

    // Recompute suggestions off the reader thread; a generation guard drops stale async results so a fast typist never sees an out-of-date popup.
    // Which lines are completable, and against what, is decided by CommandService.CompleteInputAsync (the one copy of the prefix rules), not by a leading-slash test here: the internal prefix is configurable, and a '/'-only test both missed the backslash/none prefixes and mistook the "//" server-command escape for an internal command.
    private static void RefreshSuggestions(Client client, ConsoleReader.Buffer buffer)
    {
        string text = buffer.Text;
        int cursor = Math.Clamp(buffer.CursorPosition, 0, text.Length);
        int generation = Interlocked.Increment(ref _suggestionGeneration);

        if (text.Length == 0)
        {
            ConsoleSuggestion.ClearSuggestions();
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                (ConsoleSuggestion.Suggestion[] suggestions, Tuple<int, int> range) =
                    await ComputeAsync(client, text, cursor).ConfigureAwait(false);

                lock (RowGate)
                {
                    if (generation != Volatile.Read(ref _suggestionGeneration))
                        return;

                    if (suggestions.Length == 0)
                        ConsoleSuggestion.ClearSuggestions();
                    else
                        ConsoleSuggestion.UpdateSuggestions(suggestions, range);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ConsoleSuggestion.ClearSuggestions();
            }
        });
    }

    private static async Task<(ConsoleSuggestion.Suggestion[] Suggestions, Tuple<int, int> Range)> ComputeAsync(
        Client client, string text, int cursor)
    {
        // One merged query: the internal-command tree plus the server, with the prefix rules applied once and the replacement span already expressed in this buffer's own indices.
        InputCompletion completion = await client.Commands.CompleteInputAsync(text, cursor).ConfigureAwait(false);

        var suggestions = new ConsoleSuggestion.Suggestion[completion.Suggestions.Count];
        for (int i = 0; i < suggestions.Length; i++)
        {
            ChatCompletion candidate = completion.Suggestions[i];
            suggestions[i] = new ConsoleSuggestion.Suggestion(candidate.Text, candidate.Tooltip);
        }

        return (suggestions, Tuple.Create(completion.Start, completion.End));
    }
}

using System.Text;
using Wcwidth;

namespace Mcc.Cli.Presentation;

/// <summary>
/// The text of one prompt answer while it is being typed, and what the user may see of it.
/// It holds no console state, so the masking rule can be tested without a terminal: <see cref="Display"/> is the only thing that is ever drawn.
/// </summary>
internal sealed class PromptLineEditor(bool secret, string initial = "")
{
    private readonly StringBuilder _text = new(initial);

    /// <summary>The answer typed so far.</summary>
    public string Text => _text.ToString();

    /// <summary>What may be drawn: the text itself, or one asterisk for each character of a secret.</summary>
    public string Display => secret ? new string('*', Text.EnumerateRunes().Count()) : Text;

    /// <summary>
    /// Applies one key and returns true when it submits the line.
    /// Keys without a printable character are ignored, so no shortcut can reveal a secret.
    /// </summary>
    public bool Apply(ConsoleKeyInfo key)
    {
        if (key.Key == ConsoleKey.Enter)
            return true;

        if (key.Key == ConsoleKey.Backspace)
        {
            if (_text.Length > 0)
            {
                bool pair = _text.Length > 1 && char.IsSurrogatePair(_text[^2], _text[^1]);
                _text.Length -= pair ? 2 : 1;
            }
        }
        else if (!char.IsControl(key.KeyChar))
        {
            _text.Append(key.KeyChar);
        }

        return false;
    }

    /// <summary>
    /// The input row for <paramref name="display"/>, cut from the left so that it never wraps.
    /// The prefix matches the REPL's own input line: <c>&gt;</c>, or <c>&lt;</c> when the start of the text is out of view.
    /// </summary>
    public static string Row(string display, int consoleWidth)
    {
        Rune[] runes = [.. display.EnumerateRunes()];
        int available = Math.Max(0, consoleWidth - 3); // two prefix cells, and one for the caret
        int start = runes.Length;
        while (start > 0 && Width(runes[start - 1]) <= available)
            available -= Width(runes[--start]);

        return (start == 0 ? "> " : "< ") + string.Concat(runes[start..]);
    }

    /// <summary>The number of terminal cells <paramref name="text"/> occupies.</summary>
    public static int Width(string text) => text.EnumerateRunes().Sum(Width);

    private static int Width(Rune rune) => Math.Max(0, UnicodeCalculator.GetWidth(rune));
}

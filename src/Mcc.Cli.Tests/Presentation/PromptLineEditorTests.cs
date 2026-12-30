using Mcc.Cli.Presentation;
using Xunit;

namespace Mcc.Cli.Tests.Presentation;

/// <summary>What a prompt keeps of the typed keys, and what it lets the terminal show.</summary>
public sealed class PromptLineEditorTests
{
    private static ConsoleKeyInfo Char(char c) => new(c, ConsoleKey.None, shift: false, alt: false, control: false);

    private static ConsoleKeyInfo Key(ConsoleKey key, char c = '\0', bool control = false)
        => new(c, key, shift: false, alt: false, control);

    private static PromptLineEditor Typed(bool secret, string text)
    {
        var editor = new PromptLineEditor(secret);
        foreach (char c in text)
            Assert.False(editor.Apply(Char(c)));
        return editor;
    }

    [Fact]
    public void Secret_ShowsOneAsteriskPerCharacter_AndKeepsTheText()
    {
        PromptLineEditor editor = Typed(secret: true, "p a\U0001F511ß!");

        Assert.Equal("******", editor.Display);
        Assert.Equal("p a\U0001F511ß!", editor.Text);
    }

    [Fact]
    public void Visible_ShowsTheText()
    {
        Assert.Equal("alice@example.test", Typed(secret: false, "alice@example.test").Display);
    }

    [Fact]
    public void Enter_SubmitsWithoutChangingTheText()
    {
        PromptLineEditor editor = Typed(secret: true, "secret");

        Assert.True(editor.Apply(Key(ConsoleKey.Enter, '\r')));
        Assert.Equal("secret", editor.Text);
    }

    [Fact]
    public void Backspace_RemovesAWholeCharacter()
    {
        PromptLineEditor editor = Typed(secret: true, "a\U0001F511");

        editor.Apply(Key(ConsoleKey.Backspace, '\b'));
        Assert.Equal("a", editor.Text);
        editor.Apply(Key(ConsoleKey.Backspace, '\b'));
        editor.Apply(Key(ConsoleKey.Backspace, '\b'));
        Assert.Equal(string.Empty, editor.Text);
    }

    [Fact]
    public void EditorShortcuts_NeitherChangeNorRevealASecret()
    {
        // The REPL's own reader prints its buffer on Ctrl+P and recalls history on the arrows.
        PromptLineEditor editor = Typed(secret: true, "secret");

        Assert.False(editor.Apply(Key(ConsoleKey.P, '\u0010', control: true)));
        Assert.False(editor.Apply(Key(ConsoleKey.UpArrow)));
        Assert.False(editor.Apply(Key(ConsoleKey.Tab, '\t')));
        Assert.False(editor.Apply(Key(ConsoleKey.Escape, '\u001b')));

        Assert.Equal("secret", editor.Text);
        Assert.Equal("******", editor.Display);
    }

    [Theory]
    [InlineData("abc", 20, "> abc")]
    [InlineData("abcdefg", 10, "> abcdefg")]
    [InlineData("abcdefgh", 10, "< bcdefgh")]
    [InlineData("a漢字", 7, "< 漢字")]
    [InlineData("abc", 1, "< ")]
    public void Row_NeverWraps(string display, int width, string expected)
    {
        Assert.Equal(expected, PromptLineEditor.Row(display, width));
    }
}

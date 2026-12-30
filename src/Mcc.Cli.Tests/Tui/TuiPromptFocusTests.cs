using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using Consolonia;
using Consolonia.Core.Drawing.PixelBufferImplementation;
using Consolonia.Core.Dummy;
using Mcc.Cli.Tui.Hosting;
using Mcc.Cli.Tui.Input;
using Xunit;

namespace Mcc.Cli.Tests.Tui;

/// <summary>
/// Keyboard focus in local prompt dialogs, checked in a running Consolonia application on a dummy console.
/// Typing used to go nowhere until the first Tab, so a user who typed a name, Tab and a password sent the password as the name, in clear.
/// </summary>
[Collection(AvaloniaCollection.Name)]
public sealed class TuiPromptFocusTests
{
    [Theory]
    [InlineData(true, "TextBox:name")]
    [InlineData(false, "Button:OK")]
    public async Task Dialog_FocusesItsFirstFieldOrDefaultButton(bool withFields, string expected)
    {
        // Avalonia binds its statics to one application and one thread for good, which would break every other test that creates a control, so the application gets a process of its own.
        // It is started with the runtime that runs this test, whatever its location and architecture.
        string dotnet = Path.GetFullPath(Path.Combine(
            RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        var start = new ProcessStartInfo(dotnet)
        {
            ArgumentList = { "exec", typeof(TuiPromptFocusTests).Assembly.Location, withFields.ToString() },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            string output = await process.StandardOutput.ReadToEndAsync(timeout.Token);

            Assert.True(output.Trim() == expected, $"Focused: '{output.Trim()}', expected: '{expected}'. {await error}");
        }
        finally
        {
            if (!process.HasExited)
                process.Kill();
        }
    }

    /// <summary>The entry point of this assembly, used only by the child process above. The test runner does not call it.</summary>
    internal static void Main(string[] args)
    {
        Console.WriteLine(FocusedAfterOpening(withFields: bool.Parse(args[0])));
        Environment.Exit(0);
    }

    private static string FocusedAfterOpening(bool withFields)
    {
        var lifetime = new ClassicDesktopStyleApplicationLifetime();
        AppBuilder.Configure<MccTuiApp>()
            .UseConsolonia()
            .UseConsole(new DummyConsole(100, 40))
            .UseConsoleColorMode(new RgbConsoleColorMode())
            .SetupWithLifetime(lifetime);

        Window window = lifetime.MainWindow!;
        window.Show();
        var view = (MainTuiView)window.Content!;
        var backend = new TuiBackend();
        backend.SetView(view);
        Dispatcher.UIThread.RunJobs();

        _ = TuiPrompt.AskAsync(
            backend,
            "Title",
            [],
            withFields ? [new TuiPromptField("name", "Name", Initial: "name"), new TuiPromptField("secret", "Secret", Secret: true)] : [],
            ["OK", "Cancel"]);
        Dispatcher.UIThread.RunJobs();

        return window.FocusManager?.GetFocusedElement() switch
        {
            TextBox editor => $"TextBox:{editor.Text}",
            Button button => $"Button:{button.Content}",
            var other => other?.GetType().Name ?? "nothing",
        };
    }
}

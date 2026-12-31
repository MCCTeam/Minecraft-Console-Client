using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DMCBK.Core;
using Mcc.Cli.Hosting;
using Mcc.Cli.Presentation;
using Xunit;

namespace Mcc.Cli.Tests.Fakes;

/// <summary>
/// Console input and output that a test can type into and read back, with the real REPL reader thread on the other side.
/// Use it only in the <c>console-io</c> collection: it replaces the process-wide console streams.
/// </summary>
internal sealed class FakeTerminal : IDisposable
{
    private readonly TextReader _savedIn = Console.In;
    private readonly TextWriter _savedOut = Console.Out;
    private readonly Keyboard _keyboard = new();
    private readonly Screen _screen = new();
    private readonly bool _savedRedirected = Console.IsInputRedirected;

    public FakeTerminal()
    {
        SetInputRedirected(true);
        Console.SetIn(_keyboard);
        Console.SetOut(_screen);
    }

    public string Output => _screen.Text;

    public void Type(string text) => _keyboard.Type(text);

    public Task WaitUntilReadAsync() => _keyboard.WaitUntilEmptyAsync();

    public void WhenAsked(string question, Action action) => _screen.Triggers[question.Trim()] = action;

    public void AnswerWhenAsked(string question, string answer) => WhenAsked(question, () =>
    {
        _keyboard.Type(answer);
        Thread.Sleep(100);
    });

    /// <summary>
    /// Runs the REPL, has its first command call <paramref name="ask"/>, then types one more command to prove that the REPL reads again.
    /// Returns the result and every line the REPL ran as a command.
    /// </summary>
    public async Task<(T Result, List<string> Commands)> RunInReplAsync<T>(
        Func<Task<T>> ask, string typedWithCommand = "")
    {
        await using Client client = new ClientBuilder().UseCommands().UseUsername("Tester").UseServer("localhost").Build();
        var control = new HostControl();
        var commands = new List<string>();
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        _keyboard.Type("start\n" + typedWithCommand);
        await RichConsole.RunAsync(
            client,
            control,
            async line =>
            {
                commands.Add(line);
                if (line == "after")
                    control.RequestExit(0);
                if (line != "start")
                    return;

                result.SetResult(await ask());
                _keyboard.Type("after\n");
            },
            suggestionsEnabled: true,
            timeout.Token);

        return (await result.Task.WaitAsync(timeout.Token), commands);
    }

    public void Dispose()
    {
        _keyboard.Close();
        Console.SetIn(_savedIn);
        Console.SetOut(_savedOut);
        SetInputRedirected(_savedRedirected);
    }

    // The test host inherits stdin when the tests are started from a shell, and the REPL's reader would then listen to the real keyboard instead of Console.In.
    // The runtime offers no public way to say otherwise, so its cached answer is replaced; under CI, where stdin is redirected already, nothing is touched.
    private static void SetInputRedirected(bool value)
    {
        if (Console.IsInputRedirected == value)
            return;

        FieldInfo? cached = typeof(Console).GetField("_isStdInRedirected", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.True(cached is not null, "Run this test with redirected input: the runtime's cached value has moved.");
        cached.SetValue(null, new StrongBox<bool>(value));
    }

    private sealed class Screen : StringWriter
    {
        private readonly Lock _gate = new();

        public ConcurrentDictionary<string, Action> Triggers { get; } = new();

        public string Text
        {
            get { lock (_gate) return ToString(); }
        }

        public override void WriteLine(string? value)
        {
            lock (_gate)
                base.WriteLine(value);

            foreach ((string question, Action action) in Triggers)
            {
                if (value?.Contains(question, StringComparison.Ordinal) == true && Triggers.TryRemove(question, out _))
                    action();
            }
        }
    }

    /// <summary>Keys that are typed but not read yet. An empty keyboard is not end of input: <see cref="ReadLine"/> waits, as a terminal does.</summary>
    private sealed class Keyboard : TextReader
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);
        private readonly Lock _gate = new();
        private readonly StringBuilder _keys = new();
        private volatile bool _closed;

        public void Type(string text)
        {
            lock (_gate)
                _keys.Append(text);
        }

        public async Task WaitUntilEmptyAsync()
        {
            while (Peek() != -1)
                await Task.Delay(5);

            await Task.Delay(50);
        }

        public new void Close() => _closed = true;

        public override int Peek()
        {
            lock (_gate)
                return _keys.Length == 0 ? -1 : _keys[0];
        }

        public override int Read()
        {
            lock (_gate)
            {
                if (_keys.Length == 0)
                    return -1;

                char c = _keys[0];
                _keys.Remove(0, 1);
                return c;
            }
        }

        // The runtime serialises every reader method on one lock, so a waiting ReadLine must give up in the end or it would block the reader thread for good.
        public override string? ReadLine()
        {
            var line = new StringBuilder();
            long deadline = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
            while (!_closed && Environment.TickCount64 < deadline)
            {
                int c = Read();
                if (c == '\n')
                    return line.ToString();
                if (c == -1)
                    Thread.Sleep(2);
                else
                    line.Append((char)c);
            }

            return null;
        }
    }
}

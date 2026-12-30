using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Mcc.Cli.Hosting;
using Mcc.Cli.Startup;
using Xunit;

namespace Mcc.Cli.Tests.Startup;

/// <summary>
/// Redirected streams carry UTF-8 without a byte order mark, whatever encoding the platform would pick.
/// <para>
/// The process tests start the real executable with raw pipes and a legacy default encoding: code page 437 on Windows, US-ASCII elsewhere.
/// Input and output are proved separately.
/// Code page 437 maps every byte to a character and back, so text that is misread and then miswritten returns as the original bytes and a plain round trip would pass without the fix.
/// </para>
/// </summary>
[Collection("console-io")]
public sealed class RedirectedStreamsTests : IDisposable
{
    private const string Text = "é ł § 漢字 😀";

    private static readonly byte[] ByteOrderMark = [0xEF, 0xBB, 0xBF];
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _root = Directory.CreateTempSubdirectory("mcc-redirected-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task OneShotOutput_IsUtf8()
    {
        string script = Path.Combine(_root, "show.bcn");
        await File.WriteAllTextAsync(script, $"# beacon 1\nshow \"{Text}\"\n");

        CliRun run = await RunCliAsync([], "run", script);

        Assert.Equal(HostExit.Clean, run.ExitCode);
        AssertUtf8Contains(Text, run.Output);
    }

    [Fact]
    public async Task OneShotInput_IsReadAsUtf8()
    {
        byte[] source = Encoding.UTF8.GetBytes($"# beacon 1\nshow \"{Text}\"\n");

        CliRun run = await RunCliAsync(source, "run", "--stdin", "--format", "json");

        // The JSON report escapes everything outside ASCII, so it shows what was decoded without depending on the output encoding.
        Assert.Equal(HostExit.Clean, run.ExitCode);
        Assert.True(Ascii.IsValid(run.Output));
        using JsonDocument report = JsonDocument.Parse(run.Output);
        Assert.Equal(Text, report.RootElement.GetProperty("output")[0].GetProperty("line").GetString());
    }

    [Fact]
    public async Task ErrorOutput_IsUtf8()
    {
        CliRun run = await RunCliAsync([], "run", "--" + Text);

        Assert.Equal(2, run.ExitCode);
        Assert.Empty(run.Output);
        AssertUtf8Contains(Text, run.Error);
    }

    [Fact]
    public async Task Help_IsUtf8AndKeepsAsciiGlyphs()
    {
        CliRun run = await RunCliAsync([], "--help");

        Assert.Equal(HostExit.Clean, run.ExitCode);
        AssertUtf8Contains("── Minecraft Console Client ──", run.Output);

        // Redirected output can carry emoji now, but the automatic glyph choice must still keep them out of pipes and logs.
        Assert.DoesNotContain(StrictUtf8.GetString(run.Output), char.IsSurrogate);
    }

    [Fact]
    public async Task ClassicHost_ReadsAndWritesUtf8()
    {
        string configurations = Path.Combine(_root, "configurations");
        byte[] input = Encoding.UTF8.GetBytes($"/log {Text}\n/exit\n");

        CliRun run = await RunCliAsync(input, "--configurations", configurations, "Steve", "-");

        Assert.Equal(HostExit.Clean, run.ExitCode);

        // The host and the transcript both strip section-sign codes, so only the text around them is compared; the one-shot tests cover the sign itself.
        AssertUtf8Contains("/log é ł ", run.Output);
        AssertUtf8Contains("漢字 😀", run.Output);
        AssertUtf8Contains("[MCC]", run.Error);

        // The transcript is always UTF-8, so it shows what was decoded without depending on the output encoding.
        string bundle = Assert.Single(Directory.GetFiles(Path.Combine(configurations, "logs"), "*.zip"));
        using ZipArchive archive = ZipFile.OpenRead(bundle);
        string transcript = ReadEntry(archive, "console.log");
        Assert.Contains("/log é ł ", transcript, StringComparison.Ordinal);
        Assert.Contains("漢字 😀", transcript, StringComparison.Ordinal);

        using JsonDocument system = JsonDocument.Parse(ReadEntry(archive, "system.json"));
        Assert.Equal("utf-8", system.RootElement.GetProperty("Terminal").GetProperty("OutputEncoding").GetString());
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void OnlyRedirectedStreams_AreReplaced(bool input, bool output, bool error)
    {
        TextReader savedIn = Console.In;
        TextWriter savedOut = Console.Out;
        TextWriter savedError = Console.Error;
        try
        {
            RedirectedStreams.UseUtf8(input, output, error);

            Assert.Equal(input, !ReferenceEquals(savedIn, Console.In));
            Assert.Equal(output, !ReferenceEquals(savedOut, Console.Out));
            Assert.Equal(error, !ReferenceEquals(savedError, Console.Error));
        }
        finally
        {
            Console.SetIn(savedIn);
            Console.SetOut(savedOut);
            Console.SetError(savedError);
        }
    }

    [Fact]
    public void Reader_DropsALeadingByteOrderMark()
    {
        // Windows PowerShell puts one in front of the text it pipes to a program when it is set to UTF-8.
        byte[] input = [.. ByteOrderMark, .. Encoding.UTF8.GetBytes("/log " + Text)];

        using StreamReader reader = RedirectedStreams.CreateReader(new MemoryStream(input));

        Assert.Equal("/log " + Text, reader.ReadToEnd());
    }

    [Fact]
    public void Writer_FlushesEachWriteWithoutAByteOrderMark()
    {
        using var output = new MemoryStream();
        using StreamWriter writer = RedirectedStreams.CreateWriter(output);

        writer.Write(Text);

        Assert.Equal(Encoding.UTF8.GetBytes(Text), output.ToArray());
    }

    private static void AssertUtf8Contains(string expected, byte[] actual)
    {
        string decoded = StrictUtf8.GetString(actual);
        Assert.Equal(-1, actual.AsSpan().IndexOf(ByteOrderMark));
        Assert.True(
            actual.AsSpan().IndexOf(Encoding.UTF8.GetBytes(expected)) >= 0,
            $"The UTF-8 bytes of '{expected}' are missing from: {decoded}");
    }

    private static string ReadEntry(ZipArchive archive, string name)
    {
        ZipArchiveEntry entry = archive.GetEntry(name) ?? throw new InvalidOperationException($"The bundle has no {name}.");
        using var reader = new StreamReader(entry.Open(), StrictUtf8);
        return reader.ReadToEnd();
    }

    private sealed record CliRun(int ExitCode, byte[] Output, byte[] Error);

    private async Task<CliRun> RunCliAsync(byte[] input, params string[] arguments)
    {
        using Process process = Process.Start(CreateStartInfo(arguments))
            ?? throw new InvalidOperationException("The CLI process did not start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        try
        {
            Task readOutput = process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
            Task readError = process.StandardError.BaseStream.CopyToAsync(error, timeout.Token);

            // The base streams move raw bytes: nothing on this side of the pipe encodes or decodes.
            await using (Stream stdin = process.StandardInput.BaseStream)
                await stdin.WriteAsync(input, timeout.Token);

            await Task.WhenAll(readOutput, readError, process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new CliRun(process.ExitCode, output.ToArray(), error.ToArray());
    }

    private ProcessStartInfo CreateStartInfo(string[] arguments)
    {
        // The host that runs these tests, so the child gets a matching runtime and architecture.
        string dotnet = Path.GetFullPath(Path.Combine(
            RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
        string[] command = [dotnet, "exec", Path.Combine(AppContext.BaseDirectory, "Mcc.Cli.dll"), .. arguments];

        var start = new ProcessStartInfo
        {
            WorkingDirectory = _root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (string name in start.Environment.Keys.Where(IsHostSetting).ToArray())
            start.Environment.Remove(name);

        if (OperatingSystem.IsWindows())
        {
            // CreateNoWindow gives the child its own hidden console, so the code page change reaches no other process.
            // '&&' makes the run fail when chcp does, instead of testing whatever code page the machine has.
            start.FileName = "cmd.exe";
            start.Arguments = $"/d /s /c \"chcp 437 >nul && {string.Join(' ', command.Select(part => $"\"{part}\""))}\"";
        }
        else
        {
            // .NET takes the console encoding from the charset in this name; the locale does not have to be installed.
            start.Environment["LC_ALL"] = "en_US.US-ASCII";
            start.FileName = command[0];
            foreach (string argument in command.Skip(1))
                start.ArgumentList.Add(argument);
        }

        return start;
    }

    private static bool IsHostSetting(string name)
        => name.StartsWith("MCC_", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NO_COLOR", StringComparison.OrdinalIgnoreCase);
}

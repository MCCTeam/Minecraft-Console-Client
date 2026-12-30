using System.Text;

namespace Mcc.Cli.Startup;

/// <summary>
/// Makes redirected standard streams UTF-8 without a byte order mark.
/// <para>
/// .NET encodes the standard streams with the console's encoding even when they are pipes or files.
/// On Windows that is the OEM code page, so a program that drives MCC through pipes lost every character outside it, and <c>§</c> arrived as byte 0x15.
/// Running <c>chcp 65001</c> first does not help when the program starts MCC in a new console, because a new console starts with the default code page again.
/// </para>
/// <para>
/// A stream that is attached to a terminal is left alone.
/// The terminal decides how those bytes are shown, and <see cref="Console.OutputEncoding"/> is not a private setting on Windows: assigning it changes the code page of the console window, for every program in it and after MCC exits.
/// For the same reason this class replaces the readers and writers and never assigns the console encodings.
/// </para>
/// </summary>
internal static class RedirectedStreams
{
    /// <summary>
    /// Replaces each redirected stream.
    /// Call once, before anything reads from or writes to the console.
    /// </summary>
    internal static void UseUtf8()
        => UseUtf8(Console.IsInputRedirected, Console.IsOutputRedirected, Console.IsErrorRedirected);

    /// <summary>Replaces the selected streams. Each one is independent, because a shell can redirect any subset.</summary>
    internal static void UseUtf8(bool input, bool output, bool error)
    {
        if (input)
            Console.SetIn(CreateReader(Console.OpenStandardInput()));

        if (output)
            Console.SetOut(CreateWriter(Console.OpenStandardOutput()));

        if (error)
            Console.SetError(CreateWriter(Console.OpenStandardError()));
    }

    /// <summary>
    /// Creates a UTF-8 reader that drops a leading byte order mark.
    /// Some programs send one, and it would otherwise become part of the first command.
    /// </summary>
    internal static StreamReader CreateReader(Stream stream)
        // The encoding's own preamble is what makes the reader skip the mark.
        // Detection stays off so no input can switch the stream to UTF-16 or UTF-32.
        => new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), detectEncodingFromByteOrderMarks: false);

    /// <summary>Creates a UTF-8 writer that emits no byte order mark and, like the console's own writer, flushes every write.</summary>
    internal static StreamWriter CreateWriter(Stream stream)
        => new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
}

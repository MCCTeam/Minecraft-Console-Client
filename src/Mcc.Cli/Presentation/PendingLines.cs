namespace Mcc.Cli.Presentation;

/// <summary>
/// Collects lines for a slow screen and has them drawn together, away from the threads that write them.
/// <paramref name="draw"/> runs on the thread pool, one call at a time, a moment after the first line arrives; it takes the lines with <see cref="Take"/>.
/// </summary>
internal sealed class PendingLines(Action draw)
{
    // Long enough for the lines of one command to arrive together, too short to notice.
    private static readonly TimeSpan GatherTime = TimeSpan.FromMilliseconds(10);

    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];
    private bool _drawing;

    public void Add(string line)
    {
        lock (_gate)
        {
            _lines.Add(line);
            if (_drawing)
                return;

            _drawing = true;
        }

        _ = Task.Run(DrawAsync);
    }

    /// <summary>Hands over every line added so far as one text, or null when there is none.</summary>
    public string? Take()
    {
        lock (_gate)
        {
            if (_lines.Count == 0)
                return null;

            string text = string.Join('\n', _lines);
            _lines.Clear();
            return text;
        }
    }

    private async Task DrawAsync()
    {
        while (true)
        {
            await Task.Delay(GatherTime).ConfigureAwait(false);
            try
            {
                draw();
            }
            catch (Exception ex) when (ex is IOException or ArgumentOutOfRangeException)
            {
                // The terminal went away or was resized during the write. These lines are lost; later ones may still get through.
            }

            lock (_gate)
            {
                if (_lines.Count > 0)
                    continue;

                _drawing = false;
                return;
            }
        }
    }
}

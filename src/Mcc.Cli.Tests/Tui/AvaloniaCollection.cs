using Xunit;

namespace Mcc.Cli.Tests.Tui;

/// <summary>
/// Runs the tests that create Avalonia objects one class at a time.
/// Avalonia keeps process-wide pools and property registries that expect a single UI thread. Classes that create controls or brushes in parallel can fail with "Stack empty".
/// Add this collection to every test class that creates an Avalonia object or calls code that does.
/// </summary>
[CollectionDefinition(Name)]
public sealed class AvaloniaCollection
{
    public const string Name = "avalonia";
}

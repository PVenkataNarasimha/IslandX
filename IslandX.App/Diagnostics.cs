namespace IslandX.App;

/// <summary>Where a module stands. Working is only ever set after a real check or real use succeeded.</summary>
public enum DiagState { NotTested, Working, Unavailable, Error, Off, Info }

public sealed record DiagResult(DiagState State, string Detail)
{
    public DateTime Checked { get; init; } = DateTime.Now;
}

/// <summary>One module on the Diagnostics page.</summary>
public sealed class DiagCheck
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Glyph { get; init; }

    /// <summary>The Windows API it relies on, shown under the name.</summary>
    public required string Api { get; init; }

    /// <summary>The settings page to open from the check, or null.</summary>
    public string? Page { get; init; }

    /// <summary>The state known without testing: off, unavailable, or what real use has shown.</summary>
    public required Func<DiagResult> Status { get; init; }

    /// <summary>A real test, or null where none is possible.</summary>
    public Func<Task<DiagResult>>? Test { get; init; }
}

/// <summary>
/// Results of tests and of real use (a notification arriving, say), kept while
/// IslandX runs. Not saved: a result from an earlier session proves nothing now.
/// </summary>
public static class DiagnosticsLog
{
    static readonly Dictionary<string, DiagResult> Results = [];

    public static event Action? Changed;

    public static DiagResult? Get(string id) => Results.GetValueOrDefault(id);

    public static void Set(string id, DiagResult result)
    {
        Results[id] = result;
        Changed?.Invoke();
    }
}

namespace IslandX.Core;

/// <summary>
/// Finds files by name in the user's own folders while Search is open. There is no index: nothing runs in the
/// background, nothing is kept in memory or on the disk, and the look around stops after a moment.
/// </summary>
public static class FileFinder
{
    /// <summary>How long one search may look, and how much of it: a huge folder can't keep the disk busy.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(1500);
    const int MaxEntries = 60_000, MaxDepth = 5;

    /// <summary>Folders full of files nobody looks for by name.</summary>
    static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj", "__pycache__", "venv", "target", "vendor", "build", "dist" };

    static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint, // No links: they can go round in circles.
    };

    /// <summary>
    /// The best matches, files and folders, nearest the top first: <paramref name="folders"/> themselves ("downloads"),
    /// then what is in them. A copy that lies only in the cloud is listed but never opened, so looking downloads nothing.
    /// </summary>
    public static IReadOnlyList<string> Find(IEnumerable<string> folders, string query, int most, CancellationToken stop)
    {
        var found = new List<(string Path, int Score, int Depth)>();
        if (query.Trim().Length < 2)
        {
            return [];
        }
        long end = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
        int seen = 0;
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<(string Folder, int Depth)>();
        foreach (string folder in folders.Where(Directory.Exists).Select(Path.TrimEndingDirectorySeparator))
        {
            if (Search.Score(query, Path.GetFileName(folder)) is > 0 and var score)
            {
                found.Add((folder, score, -1));
            }
            next.Enqueue((folder, 0));
        }
        while (next.TryDequeue(out var at))
        {
            if (!seenFolders.Add(at.Folder))
            {
                continue; // One of the folders lies inside another.
            }
            try
            {
                foreach (var entry in new DirectoryInfo(at.Folder).EnumerateFileSystemInfos("*", Options))
                {
                    if (stop.IsCancellationRequested || ++seen > MaxEntries || Environment.TickCount64 > end)
                    {
                        next.Clear();
                        break;
                    }
                    string name = entry.Name;
                    if (name.StartsWith('.')) // Hidden on Linux and macOS.
                    {
                        continue;
                    }
                    bool folder = entry is DirectoryInfo;
                    if (Search.Score(query, folder ? name : Path.GetFileNameWithoutExtension(name)) is var score && score == 0)
                    {
                        score = Search.Score(query, name); // "report.pdf"
                    }
                    if (score > 0)
                    {
                        found.Add((entry.FullName, score, at.Depth));
                    }
                    if (folder && at.Depth < MaxDepth && !Skipped.Contains(name))
                    {
                        next.Enqueue((entry.FullName, at.Depth + 1));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Gone or not ours: the next folder.
            }
        }
        return stop.IsCancellationRequested ? []
            : [.. found.OrderByDescending(f => f.Score).ThenBy(f => f.Depth).ThenBy(f => f.Path.Length).Select(f => f.Path).Distinct().Take(most)];
    }
}

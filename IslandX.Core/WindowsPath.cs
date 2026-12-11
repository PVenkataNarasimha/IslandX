namespace IslandX.Core;

/// <summary>
/// Windows paths as text. They come from Windows (process paths, media app ids, settings),
/// so they are read the Windows way whatever system the code runs on: <see cref="Path"/>
/// on Linux or macOS doesn't treat \ as a separator.
/// </summary>
public static class WindowsPath
{
    /// <summary>The name after the last \ or / (or a drive's "C:"), as Path.GetFileName on Windows: "C:\Games\valorant.exe" -> "valorant.exe".</summary>
    public static string FileName(string path)
    {
        int start = path.LastIndexOfAny(['\\', '/']) + 1;
        if (start == 0 && path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
        {
            start = 2; // "C:valorant.exe", relative to drive C.
        }
        return path[start..];
    }
}

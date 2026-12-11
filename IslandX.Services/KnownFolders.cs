using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>Windows' known folders (Screenshots, Downloads), wherever the user moved them (OneDrive, another drive).</summary>
public static class KnownFolders
{
    public static readonly Guid Screenshots = new("b7bede81-df94-4682-a7d8-57a52620b86f");
    public static readonly Guid Downloads = new("374de290-123f-4565-9164-39c4925e467b");

    const uint KF_FLAG_DONT_VERIFY = 0x4000;

    /// <summary>The folder's path when it exists, else null.</summary>
    public static string? Path(Guid id)
    {
        if (SHGetKnownFolderPath(id, KF_FLAG_DONT_VERIFY, IntPtr.Zero, out IntPtr raw) != 0)
        {
            return null;
        }
        try
        {
            string? path = Marshal.PtrToStringUni(raw);
            return !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(raw);
        }
    }

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}

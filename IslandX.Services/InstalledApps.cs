using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>The apps in the Start menu, Store apps too: what File Explorer shows in shell:AppsFolder.</summary>
public static class InstalledApps
{
    const string Folder = "shell:AppsFolder";
    const int NormalName = 0, NameInFolder = unchecked((int)0x80018001);

    /// <summary>Read each time it is asked for, not kept: off the UI thread, since the first time after a start can take a second or two.</summary>
    public static IReadOnlyList<SearchApp> Read()
    {
        var apps = new List<SearchApp>();
        object? folder = null, list = null;
        try
        {
            Guid item = typeof(IShellItem).GUID, enumerate = new("94f60519-2850-4924-aa5a-d15e84868039"), items = typeof(IEnumShellItems).GUID;
            SHCreateItemFromParsingName(Folder, IntPtr.Zero, ref item, out folder);
            ((IShellItem)folder).BindToHandler(IntPtr.Zero, ref enumerate, ref items, out list);
            while (((IEnumShellItems)list).Next(1, out var app, out uint got) == 0 && got == 1)
            {
                try
                {
                    string name = Name(app, NormalName), id = Name(app, NameInFolder);
                    // The Start menu's links to web pages, and what removes apps, aren't apps.
                    if (name.Length > 0 && id.Length > 0 && !id.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !name.Contains("uninstall", StringComparison.OrdinalIgnoreCase))
                    {
                        apps.Add(new(name, id));
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(app);
                }
            }
        }
        catch (Exception e) when (e is COMException or FileNotFoundException or InvalidCastException)
        {
            // No Start menu to read (a damaged shell): Search does the rest without apps.
        }
        finally
        {
            foreach (object? o in new[] { list, folder })
            {
                if (o is not null)
                {
                    Marshal.ReleaseComObject(o);
                }
            }
        }
        return apps;
    }

    public static void Start(string id) => Open($@"{Folder}\{id}");

    /// <summary>
    /// Opens a file, folder, app or web page the way File Explorer does. Through Explorer and not directly: what a
    /// packaged app starts itself would run inside its package and write its own settings there. Can take a moment.
    /// </summary>
    public static void Open(string path)
    {
        if (!OpenInRunningExplorer(path))
        {
            // Always in quotes, not only around spaces: to Explorer a comma starts something else.
            using var p = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\""));
        }
    }

    /// <summary>
    /// Asks the desktop, a window of the Explorer that runs already. Starting explorer.exe does the same, but takes
    /// half a second longer and leaves another Explorer, 46 MB, in memory for a minute each time.
    /// </summary>
    static bool OpenInRunningExplorer(string path)
    {
        const int Desktop = 8, WithObject = 1, AnyProcess = -1;
        try
        {
            object windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new("9ba05972-f6a8-11cf-a442-00a0c90a8f39"), throwOnError: true)!)!;
            if (Ask(windows, "FindWindowSW", 0, null, Desktop, 0, WithObject) is not { } desktop
                || Ask(desktop, "Document") is not { } view
                || Ask(view, "Application") is not { } shell)
            {
                return false;
            }
            AllowSetForegroundWindow(AnyProcess); // The keyboard is here: what opens may take it.
            Ask(shell, "ShellExecute", path);
            return true;
        }
        catch (Exception)
        {
            return false; // No Explorer runs, or it doesn't answer: COM has many kinds of exceptions for that.
        }
    }

    static object? Ask(object o, string name, params object?[] with) =>
        o.GetType().InvokeMember(name, BindingFlags.InvokeMethod | BindingFlags.GetProperty, null, o, with);

    static string Name(IShellItem item, int kind)
    {
        if (item.GetDisplayName(kind, out IntPtr text) != 0)
        {
            return "";
        }
        string name = Marshal.PtrToStringUni(text) ?? "";
        Marshal.FreeCoTaskMem(text);
        return name;
    }

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int process);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string name, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object result);
        void GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(int kind, out IntPtr name);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem item, out uint got);
    }
}

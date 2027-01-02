using System.Runtime.InteropServices;

namespace IslandX.App;

/// <summary>
/// The little of Windows' UI Automation that <see cref="SelectedText"/> needs, called directly. Not through WPF's
/// own classes for it (System.Windows.Automation): on Windows versions before 11, reading a selection with those ends
/// the whole program with an access violation, which can't be caught. Seen on build 20348.
/// Methods that aren't used hold the place of theirs in the COM interface: their order is what counts.
/// </summary>
static class UiAutomation
{
    public const int ClassName = 30012, IsPassword = 30019; // Properties.
    public const int TextPattern = 10014;

    public static IAutomation Start() => (IAutomation)new Automation();

    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    class Automation;

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        IElement? GetRootElement();
        void ElementFromHandle();
        void ElementFromPoint();
        IElement? GetFocusedElement();
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int property);
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        void GetCurrentPatternAs();
        void GetCachedPatternAs();
        /// <summary>Null when the element doesn't have it.</summary>
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object? GetCurrentPattern(int pattern);
    }

    [ComImport, Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITextPattern
    {
        void RangeFromPoint();
        void RangeFromChild();
        ITextRanges? GetSelection();
    }

    [ComImport, Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITextRanges
    {
        int GetLength();
        ITextRange GetElement(int index);
    }

    [ComImport, Guid("a543cc6a-f4ae-494b-8239-c814481187a8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITextRange
    {
        void Clone();
        void Compare();
        void CompareEndpoints();
        void ExpandToEnclosingUnit();
        void FindAttribute();
        void FindText();
        void GetAttributeValue();
        void GetBoundingRectangles();
        void GetEnclosingElement();
        [return: MarshalAs(UnmanagedType.BStr)]
        string? GetText(int maxLength);
    }
}

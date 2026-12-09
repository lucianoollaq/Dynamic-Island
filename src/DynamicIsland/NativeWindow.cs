using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Text;

namespace DynamicIsland;

internal static class NativeWindow
{
    public const int MouseActivateMessage = 0x0021;
    public const int HotkeyMessage = 0x0312;
    public const int DoNotActivate = 3;
    public const int KeyboardShortcut = 1;

    private const int ExtendedStyle = -20;
    private const int ToolWindowStyle = 0x00000080;
    private const int AppWindowStyle = 0x00040000;
    private const uint FrameBounds = 9;

    public static void HideFromTaskSwitcher(nint window)
    {
        int style = GetWindowLong(window, ExtendedStyle);
        SetWindowLong(window, ExtendedStyle, (style | ToolWindowStyle) & ~AppWindowStyle);
    }

    public static bool RegisterKeyboardShortcut(nint window)
    {
        const uint altControlNoRepeat = 0x4003;
        const uint keyI = 0x49;
        return RegisterHotKey(window, KeyboardShortcut, altControlNoRepeat, keyI);
    }

    public static void UnregisterKeyboardShortcut(nint window) => UnregisterHotKey(window, KeyboardShortcut);

    public static bool Overlaps(nint window, Rectangle area)
    {
        if (window == 0 || window == GetDesktopWindow() || window == GetShellWindow())
            return false;

        if (DwmGetWindowAttribute(window, FrameBounds, out var bounds, Marshal.SizeOf<Rect>()) != 0 &&
            !GetWindowRect(window, out bounds))
            return false;

        var windowArea = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        if (!windowArea.IntersectsWith(area))
            return false;

        var name = new StringBuilder(80);
        GetClassName(window, name, name.Capacity);
        return name.ToString() is not ("Progman" or "WorkerW");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out Rect bounds);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out Rect value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int style);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}

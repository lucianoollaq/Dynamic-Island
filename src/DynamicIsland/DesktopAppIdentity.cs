using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland;

internal readonly record struct DesktopProcess(string? AppId, string? Path, string? PackagedId);

internal static class DesktopAppIdentity
{
    public static DesktopProcess IdentifyWindow(nint window)
    {
        GetWindowThreadProcessId(window, out uint processId);
        if (processId is 0 or > int.MaxValue)
            return default;

        string? appId = GetWindowId(window);
        string? packagedId = GetPackagedId(processId);
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return new DesktopProcess(appId, process.MainModule?.FileName, packagedId);
        }
        catch (Exception error) when (error is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return new DesktopProcess(appId, null, packagedId);
        }
    }

    public static string? GetPackagedId(uint processId)
    {
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, processId);
        if (process.IsInvalid)
            return null;

        var appId = new StringBuilder(512);
        uint length = (uint)appId.Capacity;
        return GetApplicationUserModelId(process, ref length, appId) == 0 ? appId.ToString() : null;
    }

    private static string? GetWindowId(nint window)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref iid, out var store) != 0)
            return null;

        var key = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        PropVariant value = default;
        try
        {
            return store.GetValue(ref key, out value) == 0 && value.Type == 31
                ? Marshal.PtrToStringUni(value.Pointer) : null; // VT_LPWSTR
        }
        finally
        {
            PropVariantClear(ref value);
            Marshal.ReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PropertyKey(Guid Format, uint Id);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public nint Pointer, Extra;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid iid, out IPropertyStore store);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder appId);
}

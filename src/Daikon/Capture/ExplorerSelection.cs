using System.Runtime.InteropServices;

namespace Daikon.Capture;

/// <summary>Finds which files are selected in an Explorer window or on the desktop.</summary>
internal static class ExplorerSelection
{
    private static readonly Guid TopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid ShellBrowserId = new("000214E2-0000-0000-C000-000000000046");

    [ComImport]
    [Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindows;

    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellWindows
    {
        [DispId(1610743808)]
        int Count { get; }

        [DispId(0)]
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object Item(object index);

        [DispId(8)]
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW(ref object location, ref object root, int windowClass, out int window, int options);
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(in Guid service, in Guid id, [MarshalAs(UnmanagedType.Interface)] out object? result);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig]
        int GetWindow(out IntPtr window);
    }

    public static bool IsExplorer(IntPtr root) =>
        Native.ClassName(root) is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW";

    public static IReadOnlyList<string> GetFiles(IntPtr root)
    {
        try
        {
            var windows = (IShellWindows)new ShellWindows();
            dynamic? view = Native.ClassName(root) is "Progman" or "WorkerW"
                ? FindDesktop(windows)
                : FindWindow(windows, root);
            if (view is null)
            {
                return [];
            }

            var files = new List<string>();
            foreach (var item in view.Document.SelectedItems())
            {
                string path = item.Path;

                // Libraries, This PC and similar have no path in the file system.
                if (File.Exists(path) || Directory.Exists(path))
                {
                    files.Add(path);
                }
            }

            return files;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Log.Error("Explorer selection", e);
            return [];
        }
    }

    private static object? FindDesktop(IShellWindows windows)
    {
        object location = 0; // CSIDL_DESKTOP
        object root = Type.Missing;
        const int desktopClass = 8;
        const int needDispatch = 1;
        return windows.FindWindowSW(ref location, ref root, desktopClass, out _, needDispatch);
    }

    private static object? FindWindow(IShellWindows windows, IntPtr root)
    {
        // Every tab counts as a window here and reports the same frame; the visible tab is first in z-order.
        var activeTab = Native.FindWindowEx(root, IntPtr.Zero, "ShellTabWindowClass", null);
        object? fallback = null;
        for (var i = 0; i < windows.Count; i++)
        {
            dynamic? window = windows.Item(i);
            if (window is null || (long)window.HWND != root.ToInt64())
            {
                continue;
            }

            fallback ??= window;
            if (activeTab == IntPtr.Zero || TabOf((object)window) == activeTab)
            {
                return window;
            }
        }

        return fallback;
    }

    private static IntPtr TabOf(object window) =>
        window is IServiceProvider provider
        && provider.QueryService(TopLevelBrowser, ShellBrowserId, out var browser) == 0
        && browser is IShellBrowser shell
        && shell.GetWindow(out var handle) == 0
            ? handle
            : IntPtr.Zero;
}

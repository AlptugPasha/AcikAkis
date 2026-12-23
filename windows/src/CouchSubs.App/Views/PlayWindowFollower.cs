// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>
/// AçıkAkış: bu süreçteki oyun penceresini (yerel D3D11 penceresi, sınıf adı "AcikAkisOyunPenceresi") bulur ve saydam altyazı
/// penceresini onun görüntüsünün altına taşır (<see cref="PlayOverlayPlacement"/>). Pencere taşınınca, boyu değişince ya da
/// tam ekrana geçince altyazı da onunla gelir. Ölçüler ekran pikseli; taşıma ekran başına DPI bağlamında yapılır.
/// </summary>
internal static partial class PlayWindowFollower
{
    private const string WindowClass = "AcikAkisOyunPenceresi";
    private static readonly IntPtr PerMonitorAwareV2 = -4;
    private const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpNoOwnerZOrder = 0x0200;
    private static bool noDpiContext;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(IntPtr window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(IntPtr window, ref NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out NativeRect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    /// <summary>Bu süreçteki görünür, simge durumunda olmayan oyun penceresinin iç alanı (piksel); yoksa null.</summary>
    public static PixelRect? GameClient()
    {
        var context = EnterPixels();
        try
        {
            var me = (uint)Environment.ProcessId;
            for (var window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, WindowClass, null); window != IntPtr.Zero;
                 window = FindWindowEx(IntPtr.Zero, window, WindowClass, null))
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner != me || !IsWindowVisible(window) || IsIconic(window)) continue;
                if (!GetClientRect(window, out var client)) continue;
                var origin = new NativePoint();
                if (!ClientToScreen(window, ref origin)) continue;
                return new PixelRect(origin.X, origin.Y, origin.X + client.Right, origin.Y + client.Bottom);
            }
            return null;
        }
        finally { LeavePixels(context); }
    }

    /// <summary>Altyazı penceresini oyun görüntüsünün altına taşır; yer zaten doğruysa dokunmaz. Taşındıysa true.</summary>
    public static bool Place(IntPtr overlay, PixelRect client)
    {
        if (overlay == IntPtr.Zero) return false;
        var context = EnterPixels();
        try
        {
            if (!GetWindowRect(overlay, out var now)) return false;
            if (PlayOverlayPlacement.Place(client, now.Bottom - now.Top) is not { } target) return false;
            if (now.Left == target.Left && now.Top == target.Top && now.Right == target.Right && now.Bottom == target.Bottom) return false;
            return SetWindowPos(overlay, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height,
                SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
        }
        finally { LeavePixels(context); }
    }

    private static IntPtr EnterPixels()
    {
        if (noDpiContext) return IntPtr.Zero;
        try { return SetThreadDpiAwarenessContext(PerMonitorAwareV2); }
        catch (EntryPointNotFoundException)
        {
            noDpiContext = true;
            return IntPtr.Zero;
        }
    }

    private static void LeavePixels(IntPtr previous)
    {
        if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
    }
}

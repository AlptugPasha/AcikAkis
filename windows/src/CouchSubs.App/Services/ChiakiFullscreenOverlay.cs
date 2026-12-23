// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using System.Runtime.InteropServices;
using CouchSubs.Shell;

namespace CouchSubs.App.Services;

/// <summary>
/// Qt'nin Windows'ta OpenGL tam ekran pencereler için belgelediği DWM sorununu giderir. Tam ekran chiaki-ng
/// penceresine WS_BORDER eklemek diğer üst düzey pencerelerin (altyazının) çizilmesini sağlar. Normal pencereye
/// dokunulmaz; altyazı kapanınca yalnız bizim eklediğimiz bit geri alınır.
/// #1511: WS_BORDER ekranın dört kenarında 1 piksellik beyaz çizgi çiziyordu. Kenarlık eklenince pencere çerçeve kalınlığı
/// kadar ekran dışına taşırılır (<see cref="ChiakiBorderGeometry"/>); oyun görüntüsü ekranı tam kaplar, çizgi görünmez.
/// </summary>
internal sealed partial class ChiakiFullscreenOverlay : IDisposable
{
    private const int GwlStyle = -16;
    private const long WsBorder = 0x00800000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private IntPtr changed;
    /// <summary>Kenarlığı gizlemek için pencereye verdiğimiz yer ve öncesindeki ekran; geri alırken yalnız bu yerdeyse taşınır.</summary>
    private (PixelRect Moved, PixelRect Screen)? moved;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static partial IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(IntPtr window, out Rect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(IntPtr window, ref Point point);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    public void Refresh(RemotePlayApp selected)
    {
        var target = RemotePlayWindowStream.OverlayTarget(selected);
        if (target != changed) Restore();
        if (target == IntPtr.Zero || !IsChiaki(target) || !IsFullScreen(target)) return;
        var style = (long)GetWindowLongPtr(target, GwlStyle);
        var screen = ScreenOf(target);
        if ((style & WsBorder) != 0)
        {
            // chiaki-ng pencereyi yeniden ekran boyuna aldıysa (ör. çözünürlük değişimi) kenarlık yine ekran dışına itilir.
            if (target == changed && WindowRect(target) == screen) HideBorder(target, screen);
            return;
        }
        Marshal.SetLastPInvokeError(0);
        SetWindowLongPtr(target, GwlStyle, (IntPtr)(style | WsBorder));
        if (Marshal.GetLastPInvokeError() != 0) return;
        changed = target;
        SetWindowPos(target, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        HideBorder(target, screen);
    }

    /// <summary>#1511: eklenen çerçeve ekran içinde kalırsa dört kenarda beyaz çizgi görünür; pencere çerçeve kadar ekran
    /// dışına taşırılır. İç alan ekrandan bir piksel uzun kalır ki pencere yeniden "tam ekran" sayılıp altyazıyı örtmesin.</summary>
    private void HideBorder(IntPtr target, PixelRect screen)
    {
        if (WindowRect(target) is not { } window || ClientOnScreen(target) is not { } client) return;
        var covering = ChiakiBorderGeometry.Covering(screen, ChiakiBorderGeometry.Insets(window, client));
        if (covering == window) return;
        if (SetWindowPos(target, IntPtr.Zero, covering.Left, covering.Top, covering.Width, covering.Height, SwpNoZOrder | SwpNoActivate))
            moved = (covering, screen);
    }

    public void Restore()
    {
        var target = changed;
        var place = moved;
        changed = IntPtr.Zero;
        moved = null;
        if (target == IntPtr.Zero || !IsChiaki(target) || !IsFullScreen(target)) return;
        var style = (long)GetWindowLongPtr(target, GwlStyle);
        if ((style & WsBorder) == 0) return;
        SetWindowLongPtr(target, GwlStyle, (IntPtr)(style & ~WsBorder));
        // Pencere hâlâ bizim verdiğimiz yerdeyse ekran boyuna geri döner; chiaki-ng başka yere aldıysa dokunulmaz.
        if (place is { } p && WindowRect(target) == p.Moved)
            SetWindowPos(target, IntPtr.Zero, p.Screen.Left, p.Screen.Top, p.Screen.Width, p.Screen.Height,
                SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        else
            SetWindowPos(target, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    public void Dispose() => Restore();

    private static bool IsChiaki(IntPtr target)
    {
        GetWindowThreadProcessId(target, out var id);
        if (id == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)id);
            return string.Equals(process.ProcessName, "chiaki", StringComparison.OrdinalIgnoreCase)
                || string.Equals(process.ProcessName, "chiaki-ng", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private static PixelRect ScreenOf(IntPtr target)
    {
        var bounds = System.Windows.Forms.Screen.FromHandle(target).Bounds;
        return new PixelRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
    }

    private static PixelRect? WindowRect(IntPtr target) =>
        GetWindowRect(target, out var rect) ? new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom) : null;

    private static PixelRect? ClientOnScreen(IntPtr target)
    {
        if (!GetClientRect(target, out var rect)) return null;
        var topLeft = new Point { X = rect.Left, Y = rect.Top };
        var bottomRight = new Point { X = rect.Right, Y = rect.Bottom };
        if (!ClientToScreen(target, ref topLeft) || !ClientToScreen(target, ref bottomRight)) return null;
        return new PixelRect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    private static bool IsFullScreen(IntPtr target)
    {
        if (WindowRect(target) is not { } rect) return false;
        var screen = ScreenOf(target);
        // Görünmez DWM yeniden boyutlandırma kenarları ve #1511'deki ekran dışına taşırma GetWindowRect'e birkaç piksel ekler.
        const int tolerance = 12;
        return Math.Abs(rect.Left - screen.Left) <= tolerance && Math.Abs(rect.Top - screen.Top) <= tolerance
            && Math.Abs(rect.Right - screen.Right) <= tolerance && Math.Abs(rect.Bottom - screen.Bottom) <= tolerance;
    }
}

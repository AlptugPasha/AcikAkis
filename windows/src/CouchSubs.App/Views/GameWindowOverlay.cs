// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CouchSubs.App.Services;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>
/// Okunan oyun penceresinin (chiaki-ng, PS Remote Play, seçilen pencere) tam üstünde, kenarsız, tıklamaları geçiren saydam
/// katman (#1479, #1616; Mac GameWindowOverlayController). Telefon balonları, harita kartı ve ek alanların çevirileri burada
/// kendi yerlerinde çizilir (yayın penceresindeki <see cref="PhoneBlocksCanvas"/> ve <see cref="ScreenTextCanvas"/>); altyazı
/// satırları altyazı penceresinde kalır.
/// <para>
/// Pencerenin yeri saniyede 10 kez yoklanır (<see cref="GameWindowPlacement.TrackInterval"/>): taşınınca, boyu değişince,
/// başka ekrana geçince katman da gider. Katman Z sırasında oyun penceresinin hemen üstündedir, "her zaman üstte" değildir:
/// oyun penceresinin önüne başka bir pencere gelince katman da onun arkasında kalır. Pencere simge durumuna küçültülür,
/// başka bir masaüstüne geçer ya da kapanırsa katman gizlenir ve öğeler eskisi gibi altyazı penceresinde gösterilir
/// (<see cref="AreaChanged"/>). Yakalama yalnız oyun penceresini okuduğu için bu katman okunmaz.
/// </para>
/// <para>
/// Uygulama sistem DPI'ı ile çalışır; ölçü ve yerleştirme anlık olarak ekran başına DPI bağlamında (piksel) yapılır, katman
/// her ekranda pencereyle birebir çakışır. Bağlam desteklenmiyorsa (eski Windows 10) sistem birimleriyle sürer.
/// </para>
/// </summary>
internal sealed partial class GameWindowOverlay : Window
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20;
    private const long WsExToolWindow = 0x80;
    private const long WsExTopmost = 0x8;
    private const long WsExNoActivate = 0x08000000;
    private const uint GwHwndPrev = 3;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010, SwpNoOwnerZOrder = 0x0200;
    private static readonly IntPtr HwndTop = IntPtr.Zero;
    private static readonly IntPtr HwndNoTopmost = new(-2);
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);
    private const int DwmwaExtendedFrameBounds = 9, DwmwaCloaked = 14;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindow(IntPtr window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect value, int size);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static partial int DwmGetWindowAttributeInt(IntPtr window, int attribute, out int value, int size);

    private readonly PhoneBlocksCanvas phoneLayer = new();
    private readonly ScreenTextCanvas screenTextLayer = new();
    private readonly DispatcherTimer tracker = new() { Interval = GameWindowPlacement.TrackInterval };
    private IntPtr handle;
    private IntPtr source;
    private bool hasItems;
    /// <summary>Ekran başına DPI bağlamı bu Windows'ta yok: bir daha denenmez.</summary>
    private static bool noDpiContext;

    /// <summary>Okunan pencerenin ekrandaki yeri (piksel); izlenmiyorsa ya da görünmüyorsa null.</summary>
    public PixelRect? Area { get; private set; }

    /// <summary>Katman kullanılabilir oldu ya da artık kullanılamıyor: altyazı penceresi öğeleri yeniden dağıtır.</summary>
    public event Action? AreaChanged;

    public GameWindowOverlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Title = "AçıkAkış";
        Left = -32000;
        Top = -32000;
        Width = 16;
        Height = 9;
        UseLayoutRounding = true;
        Content = new Grid { Children = { phoneLayer, screenTextLayer } };
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            var style = (long)GetWindowLongPtr(handle, GwlExStyle);
            // Fare alttaki oyun penceresine geçer, odak alınmaz, Alt+Tab listesinde görünmez.
            SetWindowLongPtr(handle, GwlExStyle, (IntPtr)(style | WsExTransparent | WsExNoActivate | WsExToolWindow));
        };
        tracker.Tick += (_, _) => Track();
    }

    /// <summary>Yoklama açık mı (<see cref="GameWindowPlacement.Applies"/>). Kapanınca katman gizlenir; olay bildirilmez.</summary>
    public void Follow(bool on)
    {
        if (detached) on = false;
        if (on)
        {
            if (tracker.IsEnabled) return;
            tracker.Start();
            // İlk yoklama hemen ama çağıranın (altyazı penceresinin çizimi) içinde değil: bildirim onu yeniden çağırır.
            Dispatcher.BeginInvoke(() => { if (tracker.IsEnabled) Track(); }, DispatcherPriority.Background);
            return;
        }
        tracker.Stop();
        Area = null;
        source = IntPtr.Zero;
        if (IsVisible) Hide();
    }

    /// <summary>Çizilecek öğeler: telefon (sohbet paneli ya da balonlar) ve kendi yerinde çizilen ekran yazıları.</summary>
    /// <param name="subtitles">Altyazı satırlarının ekrandaki yeri (WPF birimi); ekran yazısı kutusu onunla çakışmaz.</param>
    /// <param name="square">"Köşe: Köşeli" (#1613): ekran yazısı kutularının bizim yuvarlak köşesi kalkar.</param>
    public void Show(IReadOnlyList<ScreenTranslation.Item>? phone, IReadOnlyList<ScreenTranslation.Item> inPlace, Rect? subtitles, bool square = false)
    {
        hasItems = phone is { Count: > 0 } || inPlace.Count > 0;
        phoneLayer.Show(phone);
        Rect? avoiding = null;
        if (subtitles is { } s && IsVisible && PresentationSource.FromVisual(this) is not null)
        {
            var topLeft = PointFromScreen(new Point(s.Left, s.Top));
            var bottomRight = PointFromScreen(new Point(s.Right, s.Bottom));
            avoiding = new Rect(topLeft, bottomRight);
        }
        screenTextLayer.Show(inPlace, avoiding, square);
        Present();
    }

    /// <summary>Katmanı yalnız oyun penceresi görünürken ve çizilecek bir şey varken gösterir.</summary>
    private void Present()
    {
        var wanted = Area is not null && hasItems;
        if (wanted && !IsVisible)
        {
            Show();
            Place(Area!.Value);
        }
        else if (!wanted && IsVisible) Hide();
    }

    private bool detached;

    public void Detach()
    {
        if (detached) return;
        detached = true;
        tracker.Stop();
        try { Close(); }
        catch (InvalidOperationException error) { StartupGuard.Log("Oyun penceresi katmanı kapatılamadı", error); }
    }

    /// <summary>Okunan pencerenin yerini yoklar; değiştiyse katmanı taşır ve bildirir, Z sırasını oyun penceresinin üstünde tutar.</summary>
    private void Track()
    {
        PixelRect? area;
        var dpi = EnterPixels();
        try
        {
            var info = CapturedWindow.Current;
            source = info?.Window ?? IntPtr.Zero;
            area = info is null ? null : GameWindowPlacement.Area(Probe(info));
            if (area is { } moved && IsVisible)
            {
                if (Area == area) KeepAbove();
                else Place(moved);
            }
        }
        finally { LeavePixels(dpi); }
        if (area == Area) return;
        Area = area;
        Present();
        AreaChanged?.Invoke();
    }

    private static GameWindowProbe Probe(CapturedWindow.Info info)
    {
        var window = info.Window;
        if (!IsWindow(window)) return new GameWindowProbe(false, false, false, false, null, null, info.FrameWidth, info.FrameHeight);
        PixelRect? visual = DwmGetWindowAttribute(window, DwmwaExtendedFrameBounds, out var bounds, Marshal.SizeOf<NativeRect>()) == 0
            ? new PixelRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom) : null;
        PixelRect? rect = GetWindowRect(window, out var r) ? new PixelRect(r.Left, r.Top, r.Right, r.Bottom) : null;
        var cloaked = DwmGetWindowAttributeInt(window, DwmwaCloaked, out var cloak, sizeof(int)) == 0 && cloak != 0;
        return new GameWindowProbe(true, IsWindowVisible(window), IsIconic(window), cloaked, visual, rect, info.FrameWidth, info.FrameHeight);
    }

    /// <summary>Katmanı pencerenin üstüne (piksel) taşır ve Z sırasında hemen onun üstüne koyar.</summary>
    private void Place(PixelRect area)
    {
        if (handle == IntPtr.Zero) return;
        var dpi = EnterPixels();
        try
        {
            SetWindowPos(handle, InsertAfter(), area.Left, area.Top, Math.Max(1, area.Width), Math.Max(1, area.Height),
                SwpNoActivate | SwpNoOwnerZOrder);
        }
        finally { LeavePixels(dpi); }
    }

    /// <summary>Oyun penceresi öne alındıysa (tıklandı) katman yeniden hemen üstüne konur.</summary>
    private void KeepAbove()
    {
        if (handle == IntPtr.Zero || source == IntPtr.Zero || GetWindow(source, GwHwndPrev) == handle) return;
        SetWindowPos(handle, InsertAfter(), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    /// <summary>
    /// Z sırasında katmanın konacağı yer: oyun penceresinin hemen üstündeki pencerenin arkası (yani oyun penceresinin hemen
    /// önü); oyun penceresi en öndeyse en ön. Oyun penceresi "her zaman üstte" değilken katman da değildir.
    /// </summary>
    private IntPtr InsertAfter()
    {
        if (source == IntPtr.Zero) return HwndTop;
        var sourceTopmost = ((long)GetWindowLongPtr(source, GwlExStyle) & WsExTopmost) != 0;
        var mineTopmost = ((long)GetWindowLongPtr(handle, GwlExStyle) & WsExTopmost) != 0;
        if (mineTopmost && !sourceTopmost)
            SetWindowPos(handle, HwndNoTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
        var above = GetWindow(source, GwHwndPrev);
        if (above == handle) above = GetWindow(handle, GwHwndPrev);
        return above == IntPtr.Zero ? HwndTop : above;
    }

    /// <summary>Bu iş parçacığını geçici olarak ekran başına DPI bağlamına alır (ölçüler piksel); eski bağlamı döner.</summary>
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

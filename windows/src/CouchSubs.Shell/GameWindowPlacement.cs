// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Shell;

/// <summary>
/// Görüntü bir pencereden (chiaki-ng, PS Remote Play, seçilen oyun/OBS penceresi) okunurken yerinde çevrilen öğelerin
/// (telefon balonları, harita kartı, ek alanlar) o pencerenin üstünde, kendi yerlerinde çizilmesi (#1479, #1616). Saydam
/// altyazı penceresi kullanıcının seçtiği sabit alandır; telefon ona sığdırılınca yazı küçülüyor, balonların yanına
/// düşüyordu. Mac'te aynı kurallar <c>GameWindowPlacement</c> (CouchSubsCore).
/// <para>
/// Okunan kare pencerenin tamamıdır (Windows.Graphics.Capture: DWM'nin görünen pencere sınırı; yedek yol PrintWindow:
/// GetWindowRect). Karedeki 0…1 koordinat bu dikdörtgene oranlanır. Hangisinin okunduğu karenin oranından anlaşılır; oran
/// hiçbirine uymuyorsa (pencere boyu değişti, yeni boy karesi henüz gelmedi) katman o an çizilmez, öğeler eskisi gibi
/// altyazı penceresinde kalır.
/// </para>
/// </summary>
public static class GameWindowPlacement
{
    /// <summary>Karenin oranı ile pencerenin oranı arasındaki en büyük göreli fark.</summary>
    public const double ShapeTolerance = 0.02;

    /// <summary>Yerinde çeviri katmanının yeri ne sıklıkla yoklanır (saniyede en çok 10).</summary>
    public static readonly TimeSpan TrackInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Katman bu oturumda kullanılır mı: ayar açık, altyazı bilgisayar ekranında (saydam pencere) ve görüntü bir pencereden
    /// okunuyor. Görüntü PS5/Xbox bağlantısından geliyorsa (bilgisayar ekranında oyun yok) ya da altyazı yalnız TV'de, yayın
    /// penceresinde veya OBS'deyse hiçbir şey değişmez.
    /// </summary>
    public static bool Applies(bool enabled, bool showsOnComputer, bool readsWindow, bool running) =>
        enabled && showsOnComputer && readsWindow && running;

    /// <summary>
    /// Okunan pencerenin ekrandaki yeri (piksel): kare oranına uyan aday (önce görünen sınır, sonra pencere dikdörtgeni).
    /// Pencere yoksa, simge durumundaysa, gizliyse ya da kare oranı hiçbirine uymuyorsa null (katman gizlenir).
    /// </summary>
    public static PixelRect? Area(GameWindowProbe probe)
    {
        if (!probe.Exists || !probe.Visible || probe.Minimized || probe.Cloaked) return null;
        if (probe.FrameWidth < 2 || probe.FrameHeight < 2) return null;
        foreach (var candidate in new[] { probe.Visual, probe.Window })
            if (candidate is { } rect && SameShape(probe.FrameWidth, probe.FrameHeight, rect)) return rect;
        return null;
    }

    /// <summary>Kare ile dikdörtgen aynı oranda mı (<see cref="ShapeTolerance"/> içinde).</summary>
    public static bool SameShape(int frameWidth, int frameHeight, PixelRect rect)
    {
        if (frameWidth <= 0 || frameHeight <= 0 || rect.Width <= 0 || rect.Height <= 0) return false;
        var frame = (double)frameWidth / frameHeight;
        var window = (double)rect.Width / rect.Height;
        return Math.Abs(frame - window) / frame <= ShapeTolerance;
    }

    /// <summary>Karedeki oranlı nokta (0…1, sol üst başlangıç) ekranda hangi piksel.</summary>
    public static (double X, double Y) ToScreen(double x, double y, PixelRect area) =>
        (area.Left + x * area.Width, area.Top + y * area.Height);

    /// <summary>Karedeki oranlı kutunun ekrandaki dikdörtgeni (piksel, yuvarlanmış).</summary>
    public static PixelRect ToScreen(CouchSubs.Core.TextBox box, PixelRect area)
    {
        var (left, top) = ToScreen(box.Left, box.Top, area);
        var (right, bottom) = ToScreen(box.Right, box.Bottom, area);
        return new PixelRect((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(right), (int)Math.Round(bottom));
    }

    /// <summary>Piksel dikdörtgeni WPF birimine (96 DPI = 1): 144 DPI'lı (%150) ekranda 1920 piksel 1280 birimdir.</summary>
    public static ScreenArea ToDips(PixelRect area, double dpi)
    {
        var scale = double.IsFinite(dpi) && dpi > 0 ? dpi / 96 : 1;
        return new ScreenArea(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);
    }
}

/// <summary>
/// Okunan pencerenin bir yoklaması: Win32'den gelen ham değerler (<see cref="GameWindowPlacement.Area"/> karar verir).
/// <paramref name="Visual"/> DWM'nin görünen sınırı (DWMWA_EXTENDED_FRAME_BOUNDS), <paramref name="Window"/> GetWindowRect;
/// ikisi de piksel. <paramref name="Cloaked"/>: pencere başka bir sanal masaüstünde ya da DWM tarafından gizli.
/// </summary>
public readonly record struct GameWindowProbe(bool Exists, bool Visible, bool Minimized, bool Cloaked,
    PixelRect? Visual, PixelRect? Window, int FrameWidth, int FrameHeight);

// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Shell;

/// <summary>Ekran pikseliyle bir pencere ya da ekran dikdörtgeni (Win32 RECT gibi: sağ ve alt dahil değil).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>Pencere çerçevesinin her yandaki kalınlığı (pencere dikdörtgeni ile iç alan arasındaki fark).</summary>
public readonly record struct FrameInsets(int Left, int Top, int Right, int Bottom)
{
    public bool IsEmpty => Left <= 0 && Top <= 0 && Right <= 0 && Bottom <= 0;
}

/// <summary>
/// Tam ekran chiaki-ng penceresine altyazı üstte görünsün diye eklenen WS_BORDER (#1232) ekranın dört kenarında 1 piksellik
/// açık renk bir çizgi çiziyordu (#1511). Pencere çerçeve kalınlığı kadar ekranın dışına taşırılınca çizgi görünmez, oyun
/// görüntüsü (iç alan) ekranı tam kaplar. İç alan ekranla birebir aynı boyda kalırsa Windows pencereyi yeniden "tam ekran"
/// sayıp altyazıyı örtebilir; bu yüzden iç alan ekrandan bir piksel uzun tutulur (en alttaki tek satır görünmez).
/// </summary>
public static class ChiakiBorderGeometry
{
    /// <summary>Çerçeve ekran dışında kalacak, iç alan ekranı tam kaplayıp bir piksel aşacak pencere dikdörtgeni.
    /// Çerçeve yoksa (uygulama kenarlığı kendisi kaldırdıysa) ekran dikdörtgeni olduğu gibi döner: taşırmaya gerek yok.</summary>
    public static PixelRect Covering(PixelRect screen, FrameInsets frame)
    {
        if (frame.IsEmpty) return screen;
        return new PixelRect(
            screen.Left - Math.Max(0, frame.Left),
            screen.Top - Math.Max(0, frame.Top),
            screen.Right + Math.Max(0, frame.Right),
            screen.Bottom + Math.Max(0, frame.Bottom) + 1);
    }

    /// <summary>Pencere ve iç alanın ekrandaki dikdörtgeninden çerçeve kalınlığı.</summary>
    public static FrameInsets Insets(PixelRect window, PixelRect client) =>
        new(client.Left - window.Left, client.Top - window.Top, window.Right - client.Right, window.Bottom - client.Bottom);

    /// <summary>İç alan ekranın her kenarını kaplıyor mu (görünen çerçeve çizgisi kalmadı mı).</summary>
    public static bool HidesFrame(PixelRect screen, PixelRect client) =>
        client.Left <= screen.Left && client.Top <= screen.Top && client.Right >= screen.Right && client.Bottom >= screen.Bottom;
}

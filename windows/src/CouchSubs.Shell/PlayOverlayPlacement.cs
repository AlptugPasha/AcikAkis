// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Shell;

/// <summary>
/// AçıkAkış: oyun bu bilgisayardaki kendi oyun penceremizde oynanırken saydam altyazı penceresinin yeri. Görüntü pencerenin
/// iç alanına oranı bozulmadan sığdırılır (kenarlarda siyah bant kalabilir); altyazı penceresi o görüntünün altında, ortada,
/// görüntü genişliğinin <see cref="WidthShare"/> kadarıdır; alt kenarı görüntünün altından <see cref="BottomGap"/> yukarıdadır.
/// Tüm ölçüler ekran pikseli.
/// </summary>
public static class PlayOverlayPlacement
{
    /// <summary>Altyazı penceresinin görüntü genişliğine oranı.</summary>
    public const double WidthShare = 0.86;

    /// <summary>Altyazı penceresinin alt kenarı ile görüntünün alt kenarı arası (görüntü yüksekliğine oran).</summary>
    public const double BottomGap = 0.035;

    /// <summary>Altyazı penceresi görüntünün en çok bu kadarını kaplar (yükseklik oranı).</summary>
    public const double MaxHeightShare = 0.45;

    /// <summary>Yayının oranı (PS5 her çözünürlükte 16:9 gönderir).</summary>
    public const double VideoAspect = 16.0 / 9.0;

    /// <summary>İç alanda oranı korunarak sığdırılan görüntünün yeri.</summary>
    public static PixelRect Video(PixelRect client, double aspect = VideoAspect)
    {
        if (client.Width <= 0 || client.Height <= 0 || !double.IsFinite(aspect) || aspect <= 0) return client;
        var width = (double)client.Width;
        var height = width / aspect;
        if (height > client.Height)
        {
            height = client.Height;
            width = height * aspect;
        }
        var left = client.Left + (client.Width - width) / 2;
        var top = client.Top + (client.Height - height) / 2;
        return new PixelRect((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(left + width), (int)Math.Round(top + height));
    }

    /// <summary>
    /// Altyazı penceresinin yeri: <paramref name="client"/> oyun penceresinin iç alanı, <paramref name="overlayHeight"/>
    /// altyazı penceresinin şimdiki yüksekliği. İç alan çok küçükse (simge durumu, 64 pikselden dar) null.
    /// </summary>
    public static PixelRect? Place(PixelRect client, int overlayHeight)
    {
        if (client.Width < 64 || client.Height < 36) return null;
        var video = Video(client);
        var width = (int)Math.Round(video.Width * WidthShare);
        var height = Math.Clamp(overlayHeight, 1, Math.Max(1, (int)Math.Round(video.Height * MaxHeightShare)));
        var left = video.Left + (video.Width - width) / 2;
        var bottom = video.Bottom - (int)Math.Round(video.Height * BottomGap);
        return new PixelRect(left, bottom - height, left + width, bottom);
    }
}

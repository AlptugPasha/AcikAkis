// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// "Ekranı Karart" (#1584): çeviri sürerken ekran açık kalır ama siyaha döner; çeviri, TV'ye gönderim ve ses aynen sürer.
/// Windows'ta CouchSubs'ın bulunduğu ekranı siyah bir pencere örter (altyazı penceresi onun üstünde kalır; donanım
/// parlaklığı değişmez). Bu tür yalnız durumu tutar. Karartma yalnız çeviri sürerken olur; ekran tıklayınca ya da bir
/// tuşa basınca, çeviri durunca açılır. "Çeviri Başlayınca Ekranı Karart" açıksa oturumda görüntü ilk geldiğinde bir kez
/// kendiliğinden kararır. Mac/iPhone ScreenDimmer.swift ve Android ScreenDimmer.kt aynı kural ve aynı günlük satırları.
/// </summary>
public sealed class ScreenDimmer
{
    /// <summary>Ekranın neden açıldığı (günlük satırında yazar).</summary>
    public enum WakeReason { Touch, TranslationStopped, Background }

    /// <summary>Ekran açıldı: varsa geri yüklenecek parlaklık (masaüstünde hep null).</summary>
    public sealed record Wake(double? Brightness, WakeReason Reason)
    {
        public string LogLine => $"ekran açıldı ({LogName(Reason)})";
    }

    /// <summary>"Tıklayınca ya da bir tuşa basınca açılır" yazısının yeri (ekranın payı, 0…1); her karartmada değişir.</summary>
    public readonly record struct HintSpot(double X, double Y);

    /// <summary>Telefonda karartılınca parlaklık (masaüstünde kullanılmaz; ortak sabit).</summary>
    public const double DimmedBrightness = 0.0;
    /// <summary>Yazı bu kadar saniye görünür, sonra solar.</summary>
    public const double HintSeconds = 4.0;

    public static readonly IReadOnlyList<HintSpot> HintSpots =
    [
        new(0.5, 0.5), new(0.3, 0.3), new(0.7, 0.7), new(0.7, 0.3), new(0.3, 0.7), new(0.5, 0.2), new(0.5, 0.8),
    ];

    public bool IsDimmed { get; private set; }
    /// <summary>Karartmadan önceki parlaklık; açılınca geri yüklenir.</summary>
    public double? SavedBrightness { get; private set; }
    /// <summary>Bu oturumda kaç kez karartıldı.</summary>
    public int Count { get; private set; }
    private bool autoDimmed;

    /// <summary>"Ekranı Karart" düğmesi. Çeviri sürmüyorsa ya da ekran zaten kararmışsa bir şey olmaz (false).</summary>
    public bool Dim(double? brightness, bool translating)
    {
        if (!translating || IsDimmed) return false;
        IsDimmed = true;
        SavedBrightness = brightness;
        Count++;
        return true;
    }

    /// <summary>Görüntü geldi. "Çeviri Başlayınca Ekranı Karart" açıksa oturumda yalnız ilk seferde karartır.</summary>
    public bool StreamingStarted(bool autoDim, double? brightness)
    {
        if (!autoDim || autoDimmed) return false;
        autoDimmed = true;
        return Dim(brightness, translating: true);
    }

    /// <summary>Ekran açılır; kararmamışsa null. Çeviri durunca kendiliğinden karartma da sıfırlanır.</summary>
    public Wake? WakeUp(WakeReason reason)
    {
        if (reason == WakeReason.TranslationStopped) autoDimmed = false;
        if (!IsDimmed) return null;
        IsDimmed = false;
        var brightness = SavedBrightness;
        SavedBrightness = null;
        return new Wake(brightness, reason);
    }

    /// <summary>Bu karartmada yazının yeri.</summary>
    public HintSpot Spot => HintSpots[Math.Max(0, Count - 1) % HintSpots.Count];

    /// <summary>Günlük satırı: "ekran karartıldı (elle)" ya da "ekran karartıldı (çeviri başlayınca)".</summary>
    public static string DimmedLine(bool automatic) => $"ekran karartıldı ({(automatic ? "çeviri başlayınca" : "elle")})";

    /// <summary>Telefonda karartma yalnız altyazı o telefonun ekranında değilse anlamlı (ortak kural; Windows'ta altyazı penceresi karartmanın üstünde kalır).</summary>
    public static bool AllowedOnPhone(bool showsSubtitlesOnPhone) => !showsSubtitlesOnPhone;

    private static string LogName(WakeReason reason) => reason switch
    {
        WakeReason.Touch => "dokunuldu",
        WakeReason.TranslationStopped => "çeviri durdu",
        _ => "uygulama arka plana geçti",
    };
}

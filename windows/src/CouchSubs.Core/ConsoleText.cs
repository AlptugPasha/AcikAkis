// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Konsolun adını taşıyan ekran metinleri: konsol Xbox seçiliyken "PS5" yazmaz (#1470). Mac ve iPhone'daki ConsoleText
/// (mac/CouchSubs/UI/XboxText.swift) ile aynı anahtarlar; Android aynı metinleri strings.xml'deki <c>_xbox</c> eşlerinden alır.
/// </summary>
public static class ConsoleText
{
    /// <summary>Ana ekran "Görüntü durdu" kartının başlığı.</summary>
    public static string PictureStoppedTitle(Localizer text, bool xbox, int seconds) =>
        text.Format(xbox ? "The Xbox picture hasn't arrived for %lld seconds." : "The PS5 picture hasn't arrived for %lld seconds.", seconds);

    /// <summary>Ana ekran "Görüntü durdu" kartının açıklaması.</summary>
    public static string PictureStoppedMessage(Localizer text, bool xbox) => text[xbox
        ? "The connection may have weakened. CouchSubs is trying to reconnect; if it doesn't, check that you're on the same Wi-Fi network as the Xbox and using 5 GHz."
        : "The connection may have weakened. CouchSubs is trying to reconnect; if it doesn't, check that you're on the same Wi-Fi network as the PS5 and using 5 GHz."];

    /// <summary>Ekran çevirisi istendi ama konsoldan henüz görüntü yok (TV'de kısa altyazı).</summary>
    public static string ScreenNoPicture(Localizer text, bool xbox) => text[xbox
        ? "Couldn't capture the screen: no picture from the Xbox yet."
        : "Couldn't capture the screen: no picture from the PS5 yet."];
}

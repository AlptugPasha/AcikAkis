// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Shell;

/// <summary>AçıkAkış "Uzaktan Oynatma" sekmesinin yazıları (test edilebilsin diye arayüzden ayrı).</summary>
public static class PlayViewText
{
    public readonly record struct StateView(string Text, StatusTone Tone, string Button);

    /// <summary>PS5 kartının durumu ve düğmesi.</summary>
    public static StateView State(bool ready, bool starting, bool running, StatusTone liveTone)
    {
        if (starting) return new("Bağlanıyor…", StatusTone.Idle, "Bağlanıyor…");
        if (running)
            return liveTone switch
            {
                StatusTone.Good => new("Bağlı · oynanıyor", StatusTone.Good, "Bağlantıyı Kes"),
                StatusTone.Warning => new("Bağlantı koptu · yeniden deneniyor", StatusTone.Warning, "Bağlantıyı Kes"),
                _ => new("Bağlanıyor…", StatusTone.Idle, "Bağlantıyı Kes"),
            };
        return ready ? new("Hazır · bağlı değil", StatusTone.Good, "Bağlan ve Oyna") : new("Kurulmadı", StatusTone.Idle, "Bağlan ve Oyna");
    }

    /// <summary>Konsolun adresi; ağda bulunamadıysa (yayın adresi) "ağda aranacak".</summary>
    public static string Address(string? host) =>
        string.IsNullOrWhiteSpace(host) || host == "255.255.255.255" ? "Adres: bağlanırken ağda aranacak" : $"Adres: {host}";

    public static string Resolution(int height) => height switch
    {
        2160 => "4K (2160p)",
        1440 => "1440p",
        _ => $"{height}p",
    };
}

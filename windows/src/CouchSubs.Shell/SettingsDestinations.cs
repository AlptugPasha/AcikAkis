// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Shell;

/// <summary>
/// Sadeleştirilmiş Ayarlar'ın açılabilen sayfaları (Windows): beş ana bölüm (<see cref="SettingsGroup"/>, aynı sıra) ve
/// "›" satırıyla açılan alt sayfalar. Sayı, SettingsView'daki sekme sırasıdır.
/// </summary>
public enum SettingsDestination
{
    Translation, Subtitles, Reading, Devices, App,
    /// <summary>Uygulama › Gelişmiş.</summary>
    Advanced,
    /// <summary>Çeviri › Paketler.</summary>
    Packs,
    /// <summary>Çeviri › Türkçe Seslendirme.</summary>
    Dubbing,
    /// <summary>Okuma › Ek Alanlar.</summary>
    ExtraAreas,
    /// <summary>Okuma › Oyun Profilleri.</summary>
    GameProfiles,
    /// <summary>Okuma › Klavye Kısayolları.</summary>
    Shortcuts,
    /// <summary>AçıkAkış › Yayın ve Oyun (ana bölüm; sekmesi sonda durur, gezinmede Cihazlar'dan önce).</summary>
    Play,
}

public static class SettingsDestinations
{
    /// <summary>Gezinmede seçili görünen ana bölüm (alt sayfada üst bölümü; Gelişmiş'te Uygulama).</summary>
    public static SettingsDestination Parent(this SettingsDestination page) => page switch
    {
        SettingsDestination.Advanced => SettingsDestination.App,
        SettingsDestination.Packs or SettingsDestination.Dubbing => SettingsDestination.Translation,
        SettingsDestination.ExtraAreas or SettingsDestination.GameProfiles or SettingsDestination.Shortcuts => SettingsDestination.Reading,
        _ => page,
    };

    /// <summary>Alt sayfa mı (başında üst bölüme dönüş düğmesi).</summary>
    public static bool IsSubpage(this SettingsDestination page) => page.Parent() != page;

    /// <summary>Bölümün sayfası (Gelişmiş, Uygulama'nın alt sayfasıdır).</summary>
    public static SettingsDestination Of(SettingsGroup group) => group switch
    {
        SettingsGroup.Subtitles => SettingsDestination.Subtitles,
        SettingsGroup.Reading => SettingsDestination.Reading,
        SettingsGroup.Devices => SettingsDestination.Devices,
        SettingsGroup.App => SettingsDestination.App,
        SettingsGroup.Advanced => SettingsDestination.Advanced,
        _ => SettingsDestination.Translation,
    };

    /// <summary>
    /// Eski bölüm kimliği (Mac SettingsSection adları; Windows'un eski NavItem sırası 0–8) → yeni yer. Bölüm eşlemesi
    /// <see cref="SettingsChoices.GroupOfLegacySection"/>'dır; kendi sayfası kalan eski bölümler (Oyun Paketleri, Türkçe
    /// Seslendirme, Klavye Kısayolları) doğrudan o alt sayfayı açar.
    /// </summary>
    public static SettingsDestination? OfLegacySection(string id)
    {
        if (SettingsChoices.GroupOfLegacySection(id) is not { } group) return null;
        return id.ToLowerInvariant() switch
        {
            "packs" => SettingsDestination.Packs,
            "dubbing" => SettingsDestination.Dubbing,
            "shortcuts" => SettingsDestination.Shortcuts,
            _ => Of(group),
        };
    }

    /// <summary>Windows'un eski ayar sayfası sırası (0 Temel … 8 Konsol ve Kaynak) → yeni yer; bilinmeyen sırada null.</summary>
    public static SettingsDestination? OfLegacyPage(int index) =>
        index >= 0 && index < SettingsChoices.LegacySections.Count ? OfLegacySection(SettingsChoices.LegacySections[index].Id) : null;
}

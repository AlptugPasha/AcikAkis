// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.RemotePlay;

/// <summary>Konsol türü: PS5 ya da PS4 (PS4 Pro dahil). Mac/iPhone <c>ConsoleKind</c>, Android <c>ConsoleKind</c> ile aynı kural.</summary>
public enum ConsoleKind
{
    PS5,
    PS4,
}

/// <summary>
/// Konsolun adını taşıyan durum metni (bağlanıyor, ulaşılamıyor, kopma nedenleri; TV notu) bu konsolun adıyla (#1648).
/// Metinler PS5 için yazılı; PS4'te ad ve Türkçe ekleri uyarlanır ("PS5'in" → "PS4'ün", "PS5'i" → "PS4'ü"; "'e", "'te",
/// "'ten" aynı kalır). Mac/iPhone <c>ConsoleKind.named</c>, Android <c>ConsoleKind.named</c> ile aynı kural.
/// </summary>
public static class ConsoleNames
{
    private static readonly System.Text.RegularExpressions.Regex Genitive = new(@"PS5'in(?!\p{L})");
    private static readonly System.Text.RegularExpressions.Regex Accusative = new(@"PS5'i(?!\p{L})");

    /// <summary>Kullanıcıya yazılan ad ("PS5", "PS4").</summary>
    public static string Title(ConsoleKind kind) => kind == ConsoleKind.PS4 ? "PS4" : "PS5";

    public static string Named(ConsoleKind kind, string text) => kind != ConsoleKind.PS4 ? text
        : Accusative.Replace(Genitive.Replace(text, "PS4'ün"), "PS4'ü").Replace("PS5", "PS4", StringComparison.Ordinal);

    private static readonly (System.Text.RegularExpressions.Regex Pattern, string Word)[] NeutralSuffixes =
        [.. new[] { ("PS5'teki", "konsoldaki"), ("PS5'ten", "konsoldan"), ("PS5'te", "konsolda"), ("PS5'in", "konsolun"),
                    ("PS5'le", "konsolla"), ("PS5'i", "konsolu"), ("PS5'e", "konsola") }
            .Select(pair => (new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(pair.Item1) + @"(?!\p{L})"), pair.Item2))];
    private static readonly System.Text.RegularExpressions.Regex SentenceStart = new(@"(^|[.!?:]\s+)(konsol|console)");

    /// <summary>Türü bilinmeyen konsol için PS5 metni (elle yazılan adres yanıt vermedi, tür "Otomatik"; #1672): "PS5'i eşle" →
    /// "Konsolu eşle", "PS5 yanıt vermedi" → "Konsol yanıt vermedi", "the PS5" → "the console". "PS5 / PS4" olduğu gibi kalır.
    /// Mac/iPhone <c>ConsoleKind.neutral</c>, Android <c>ConsoleKind.neutral</c> ile aynı kural.</summary>
    public static string Neutral(string text)
    {
        const string keep = "\u0001";
        var output = text.Replace("PS5 / PS4", keep, StringComparison.Ordinal);
        var turkish = output.Any(c => "çğıöşüÇĞİÖŞÜ".Contains(c));
        foreach (var (pattern, word) in NeutralSuffixes) output = pattern.Replace(output, word);
        output = output.Replace("PS5's", "console's", StringComparison.Ordinal).Replace("PS5", turkish ? "konsol" : "console", StringComparison.Ordinal);
        output = SentenceStart.Replace(output, match => match.Groups[1].Value + char.ToUpperInvariant(match.Groups[2].Value[0]) + match.Groups[2].Value[1..]);
        return output.Replace(keep, "PS5 / PS4", StringComparison.Ordinal);
    }

    /// <summary><paramref name="kind"/> biliniyorsa onun adıyla (<see cref="Named"/>), bilinmiyorsa (null) nötr (<see cref="Neutral"/>).</summary>
    public static string Label(ConsoleKind? kind, string text) => kind is { } known ? Named(known, text) : Neutral(text);
}

/// <summary>
/// libchiaki'nin konsol hedefi (<c>ChiakiTarget</c>): kayıtta ve oturumda hangi protokol sürümünün kullanılacağı. Değerler
/// chiaki'nin sayılarıyla aynıdır (common.h). Keşif yanıtındaki <c>system-version</c>'dan
/// <c>chiaki_discovery_host_system_version_target</c> ile aynı eşlemeyle seçilir. PS4 7.0 öncesi kayıt PSN çevrimiçi kimliği
/// ister; uygulama yalnız hesap kimliğini bilir, o sürümler desteklenmez.
/// </summary>
public static class ConsoleTarget
{
    public const int Ps4Unknown = 0;
    public const int Ps4V8 = 800;
    public const int Ps4V9 = 900;
    public const int Ps4V10 = 1000;
    public const int Ps5Unknown = 1_000_000;
    public const int Ps5V1 = 1_000_100;

    /// <summary>Kurulumdaki arama ikisini de bulur; kayıtlı konsol yalnız kendi türüyle aranır.</summary>
    public static readonly IReadOnlyList<ConsoleKind> All = [ConsoleKind.PS5, ConsoleKind.PS4];

    /// <summary>Keşif yanıtından hedef: PS5 her zaman <see cref="Ps5V1"/>; PS4 sistem yazılımına göre (8.0 ve sonrası
    /// <see cref="Ps4V10"/>, 7.x <see cref="Ps4V9"/>, daha eski <see cref="Ps4V8"/>; sürüm bilinmiyorsa en yenisi).</summary>
    public static int From(ConsoleKind kind, string? systemVersion)
    {
        if (kind == ConsoleKind.PS5) return Ps5V1;
        var digits = new string([.. (systemVersion ?? "").Trim().TakeWhile(char.IsAsciiDigit)]);
        if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version)
            || version <= 0) return Ps4V10;
        if (version >= 8_000_000) return Ps4V10;
        if (version >= 7_000_000) return Ps4V9;
        return Ps4V8;
    }

    public static ConsoleKind KindOf(int target) => target >= Ps5Unknown ? ConsoleKind.PS5 : ConsoleKind.PS4;

    /// <summary>Kullanıcıya ve günlüğe yazılan ad.</summary>
    public static string Name(this ConsoleKind kind) => kind == ConsoleKind.PS5 ? "PS5" : "PS4";

    /// <summary>İyelik eki ile ad ("PS5'in", "PS4'ün"); günlük satırları için.</summary>
    public static string Genitive(this ConsoleKind kind) => kind == ConsoleKind.PS5 ? "PS5'in" : "PS4'ün";

    /// <summary>Yerel aramanın tür bitleri (couchsubs_native.h CS_KIND_PS5 / CS_KIND_PS4).</summary>
    internal static int NativeMask(IEnumerable<ConsoleKind> kinds) =>
        kinds.Aggregate(0, (mask, kind) => mask | (kind == ConsoleKind.PS5 ? 1 : 2));
}

/// <summary>Kurulumdaki konsol aramasının remoteplay.log satırı (Mac/iPhone ve Android <c>ConsoleSearchLog</c> ile aynı).
/// PS4'te kaydın hangi hedefle yapılacağı da yazılır (sistem yazılımından seçilen <see cref="ConsoleTarget"/>).</summary>
public static class ConsoleSearchLog
{
    public static string Line(IReadOnlyList<ConsoleInfo> found) => "Konsol araması: " + (found.Count == 0 ? "bulunamadı"
        : string.Join(", ", found.Select(c => $"{c.Name} {c.Host}"
            + (c.Kind == ConsoleKind.PS4 ? $" (PS4, hedef {c.Target ?? ConsoleTarget.Ps4V10})" : "")
            + (c.IsAwake ? "" : " (dinlenmede)"))));
}

// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Otomatik ekran yazısı alanında okunan satırların hangi süzgeçte atıldığı (#1774 tanısı, davranışı değiştirmez). Okuma boş
/// olmadığı hâlde bütün satırlar süzgeçlerde elenince alan "yazı okunmadı" diye reddediliyordu; hangi süzgecin attığı
/// günlükte görünmüyordu. Ret satırına <see cref="Summary"/> eklenir: "okunan 7: sözcük değil 3, düşük güven 2; atılan:
/// «…», «…»". Süzgeç adları sabit sırada (<see cref="Order"/>), sıfır olanlar yazılmaz; ilk iki atılan satırın ilk 30
/// karakteri (sondaki boşluk kırpılır). Mac/iPhone ReadTally.swift ve Android ReadTally.kt aynı; ortak deneme dosyası
/// core/Tests/CouchSubsCoreTests/Fixtures/read-tally.json.
/// </summary>
public sealed class ReadTally(int read = 0)
{
    /// <summary>Süzgeçlerin günlükteki sırası (okuma hattındaki sırayla); bilinmeyen ad sona, eklendiği sırayla.</summary>
    public static readonly IReadOnlyList<string> Order =
    [
        "telefon", "altyazı", "harita tuş çubuğu", "tuş çubuğu", "çöp", "paket etiketi", "eğik", "tuhaf harf", "logo",
        "sözcük değil", "saat", "kenar", "düşük güven", "emin değil",
    ];

    internal const int ExcerptLength = 30;

    private readonly Dictionary<string, int> counts = [];
    private readonly List<string> extra = [];
    private readonly List<string> samples = [];

    /// <summary>Süzgeçlerden önce okunan satır sayısı.</summary>
    public int Read { get; set; } = read;

    /// <summary><paramref name="text"/> satırı <paramref name="filter"/> süzgecinde atıldı.</summary>
    public void Drop(string filter, string text)
    {
        if (!counts.ContainsKey(filter) && !Order.Contains(filter)) extra.Add(filter);
        counts[filter] = counts.GetValueOrDefault(filter) + 1;
        if (samples.Count >= 2) return;
        var plain = IconText.Plain(text);
        if (plain.Length == 0) return;
        samples.Add(plain.Length > ExcerptLength ? plain[..ExcerptLength].TrimEnd() + "…" : plain);
    }

    /// <summary>Süzgeçten geçerse true; geçmezse atılan satırı sayar.</summary>
    internal bool Keep(string filter, string text, bool kept)
    {
        if (!kept) Drop(filter, text);
        return kept;
    }

    /// <summary><paramref name="before"/>'da olup <paramref name="after"/>'da kalmayan satırlar (metne göre) <paramref name="filter"/>'da atıldı.</summary>
    internal void Dropped(string filter, IReadOnlyList<TextLine> before, IReadOnlyList<TextLine> after)
    {
        if (before.Count <= after.Count) return;
        var left = after.Select(line => line.Text).ToList();
        List<string> gone = [];
        foreach (var line in before)
        {
            var at = left.IndexOf(line.Text);
            if (at >= 0) left.RemoveAt(at); else gone.Add(line.Text);
        }
        for (var i = 0; i < before.Count - after.Count; i++) Drop(filter, i < gone.Count ? gone[i] : "");
    }

    /// <summary>Okunan satır ve süzgeç sayıları: "okunan 7: sözcük değil 3, düşük güven 2" (seyreltme anahtarı).</summary>
    public string Counts
    {
        get
        {
            var parts = Order.Concat(extra).Where(counts.ContainsKey).Select(name => $"{name} {counts[name]}").ToList();
            return $"okunan {Read}" + (parts.Count == 0 ? "" : ": " + string.Join(", ", parts));
        }
    }

    /// <summary>Günlük satırı: sayılar ve ilk iki atılan satır.</summary>
    public string Summary =>
        Counts + (samples.Count == 0 ? "" : "; atılan: " + string.Join(", ", samples.Select(sample => $"«{sample}»")));

    /// <summary>
    /// Ret satırının kendi seyreltmesi: aynı alan + aynı sayılar <see cref="RepeatMs"/>'de bir (DropLog'un dakika ve tekrar
    /// sınırına takılmaz).
    /// </summary>
    public sealed class Log
    {
        public const long RepeatMs = 15_000;
        private readonly Dictionary<string, long> seen = [];

        public bool Due(string area, string counts, long now)
        {
            var key = area + "|" + counts;
            lock (seen)
            {
                if (seen.TryGetValue(key, out var last) && now >= last && now - last < RepeatMs) return false;
                if (seen.Count > 128) seen.Clear();
                seen[key] = now;
                return true;
            }
        }
    }
}

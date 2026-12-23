// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;

namespace CouchSubs.Core;

/// <summary>
/// Ekran yazısı çevirisinin takibi (Mac: CouchSubsCore/ScreenPresence.swift, Android: ScreenPresence.kt; aynı kural, aynı
/// eşikler): her karede, çevirisi gösterilen her öğenin kutusunun küçük gri izi (<see cref="Cols"/> x <see cref="Rows"/>) ilk
/// görüldüğü izle karşılaştırılır (Pearson ilintisinin büyüklüğü; seçim gezince ters dönen renk aynı yazıdır). İz düzleşti
/// ya da ilinti <see cref="InstantCorrelation"/>'ın altında: çeviri aynı karede kalkar. <see cref="GoneCorrelation"/>'ın altında
/// <see cref="SettleMs"/> kalırsa da kalkar; <see cref="BackCorrelation"/>'a <see cref="SettleMs"/> çıkarsa geri
/// gelir. İlk izi düz öğe hemen yok sayılır. "Ekranı çevir" (tek seferlik) öğeleri anında kalkmaz (CS-K8SY6V): başvuru izi
/// yazılı görünür öğelerin çoğunluğu en az <see cref="OneShotSettleMs"/> (1 sn) bozuk kaldıysa o karede izi bozuk
/// olan bütün "Ekranı çevir" öğeleri birlikte kalkar; çoğu yerindeyken tek öğe kalkmaz, ilk izi düz öğe yalnız bu çoğunlukla
/// kalkar. Telefon kartı, balonlar, sohbet paneli ve özgün stili olmayan öğe izlenmez. Bekleme kare sayısıyla değil karelerin
/// zamanıyla ölçülür (SubtitleServer.Observe her karede çağrılıyor; "5 kare (~1 sn)" 20 kare/sn akışta 0,25 sn ediyordu,
/// CS-5NXRMB): süre bozulmadan önceki son karenin zamanından (en çok <see cref="FrameGapMs"/> geriden) ölçülür, tek karelik
/// sapma hiçbir hızda karar vermez (<see cref="SettleFrames"/>).
/// Ortak deneme dosyası core/Tests/CouchSubsCoreTests/Fixtures/screen-presence.json.
/// </summary>
public sealed class ScreenPresence
{
    public const int Cols = 24;
    public const int Rows = 6;
    public const double GoneCorrelation = 0.5;
    public const double InstantCorrelation = 0.3;
    public const double BackCorrelation = 0.8;
    /// <summary>Belirsiz sapma ya da geri gelme bu kadar (ms) sürmeden karar verilmez (eskiden 2 kare; 20 kare/sn akışta 100 ms).</summary>
    public const long SettleMs = 100;
    /// <summary>Karar en az bu kadar karede görülmeli: tek karelik sapma hiçbir kare hızında karar vermez.</summary>
    public const int SettleFrames = 2;
    /// <summary>"Ekranı çevir" öğelerinin çoğunluğu bu kadar süre (ms) üst üste bozuk kalmadan hiçbiri kalkmaz.</summary>
    public const long OneShotSettleMs = 1000;
    /// <summary>Bozulmanın başlangıcı önceki karenin zamanıdır, ama en çok bu kadar (ms) geriden (kare arası uzunsa süre şişmesin).</summary>
    public const long FrameGapMs = 200;
    public const double FlatDeviation = 6.0;
    /// <summary>Bir hücreden en çok bu kadar x bu kadar piksel örneklenir (büyük kutuda maliyet sınırı).</summary>
    private const int CellSamples = 8;

    private sealed class Entry(int[] reference, bool visible, bool flatReference, long seenAt)
    {
        /// <summary>İzin en son ölçüldüğü karenin zamanı (ms).</summary>
        internal long SeenAt { get; set; } = seenAt;
        /// <summary>Bozulmanın (ya da geri gelmenin) başladığı an: önceki karenin zamanı, en çok <see cref="FrameGapMs"/> geriden.</summary>
        internal long Since { get; set; }
        /// <summary>Bozukluk (ya da geri gelme) en az <paramref name="ms"/> ve en az <see cref="SettleFrames"/> karedir sürüyor mu.</summary>
        internal bool Lasted(long ms, long time) => Streak >= SettleFrames && time - Since >= ms;
        /// <summary>Kararın günlükteki süresi: "1000 ms, 5 kare".</summary>
        internal string Span(long time) => $"{time - Since} ms, {Streak} kare";
        internal int[] Reference { get; } = reference;
        internal bool Visible { get; set; } = visible;
        internal int Streak { get; set; }
        /// <summary>"Ekranı çevir" öğesinin ilk izi düz: ilintisi ölçülemez, çoğunlukta sayılmaz.</summary>
        internal bool FlatReference { get; } = flatReference;
    }

    private sealed record Look(string Key, Entry Entry, double? Score, double Deviation, bool Bad);

    private Dictionary<string, Entry> entries = [];

    /// <summary>
    /// Son <see cref="Visible"/> çağrısında görünürlüğü değişen öğelerin (sırasıyla) nedeni: kaldırma türü (anlık, yerleşik,
    /// çoğunluk), ilinti ve iz sapması (günlük için; <see cref="Note"/>).
    /// </summary>
    public IReadOnlyDictionary<int, string> Reasons { get; private set; } = new Dictionary<int, string>();

    public static bool Tracks(ScreenTranslation.Item item) => item.Look is not null && ScreenFit.TakesPart(item) && item.Panel is null;

    private static string Key(ScreenTranslation.Item item)
    {
        static long R(double v) => (long)Math.Round(v * 1000, MidpointRounding.AwayFromZero);
        return $"{item.Source}|{R(item.Box.Left)},{R(item.Box.Top)},{R(item.Box.Right)},{R(item.Box.Bottom)}";
    }

    /// <summary>İki izin ilintisinin büyüklüğü (0…1); biri düzse null.</summary>
    internal static double? Correlation(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count || a.Count == 0) return null;
        double n = a.Count, ma = a.Sum() / n, mb = b.Sum() / n, sab = 0, saa = 0, sbb = 0;
        for (var i = 0; i < a.Count; i++)
        {
            double x = a[i] - ma, y = b[i] - mb;
            sab += x * y;
            saa += x * x;
            sbb += y * y;
        }
        if (Math.Sqrt(saa / n) < FlatDeviation || Math.Sqrt(sbb / n) < FlatDeviation) return null;
        return Math.Abs(sab / Math.Sqrt(saa * sbb));
    }

    /// <summary>İzin parlaklık sapması (standart sapma).</summary>
    internal static double Deviation(IReadOnlyList<int> a)
    {
        if (a.Count == 0) return 0;
        double n = a.Count, m = a.Sum() / n;
        return Math.Sqrt(a.Sum(v => (v - m) * (v - m)) / n);
    }

    private static bool Flat(IReadOnlyList<int> a) => a.Count == 0 || Deviation(a) < FlatDeviation;

    /// <summary>Günlük notu: "çoğunluk 3/3, 1000 ms, 5 kare; ilinti 0,12, iz sapması 3,4" (Mac/Android aynı biçim).</summary>
    public static string Note(string? kind, double? score, double deviation)
    {
        static string Number(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture).Replace('.', ',');
        var measured = $"ilinti {(score is { } s ? Number(s, "0.00") : "yok")}, iz sapması {Number(deviation, "0.0")}";
        return kind is null ? measured : $"{kind}; {measured}";
    }

    /// <summary>
    /// Bu karede görünür olan öğeler. <paramref name="patch"/>: öğenin kutusunun bu karedeki izi (null: kutu karenin dışında,
    /// öğe görünür kalır). Listede olmayan öğeler unutulur. <paramref name="oneShot"/>: listenin başındaki bu kadar öğe
    /// "Ekranı çevir" sonucudur (anında kalkmaz, çoğunlukla kalkar). <paramref name="time"/>: karenin zamanı (ms, tekdüze
    /// saat); bekleme süreleri bununla ölçülür.
    /// </summary>
    public IReadOnlyList<bool> Visible(IReadOnlyList<ScreenTranslation.Item> items, Func<TextBox, IReadOnlyList<int>?> patch,
                                       long time, int oneShot = 0)
    {
        var kept = new Dictionary<string, Entry>();
        var looks = new List<Look?>(items.Count);
        var result = new List<bool>(items.Count);
        var reasons = new Dictionary<int, string>();
        // 1. Her öğenin izi ölçülür, bozuk (ya da geri gelen) kare sayısı güncellenir.
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (!Tracks(item)) { looks.Add(null); result.Add(true); continue; }
            var key = Key(item);
            var now = patch(item.Box);
            if (now is null)
            {
                if (entries.TryGetValue(key, out var old)) kept[key] = old;
                looks.Add(null);
                result.Add(old?.Visible ?? true);
                continue;
            }
            if (!kept.TryGetValue(key, out var entry) && !entries.TryGetValue(key, out entry))
            {
                var flat = Flat(now);
                entry = new Entry([.. now], index < oneShot || !flat, index < oneShot && flat, time);
                kept[key] = entry;
                looks.Add(null);
                result.Add(entry.Visible);
                continue;
            }
            var measured = Correlation(entry.Reference, now);
            var score = measured ?? 0;
            var flips = entry.Visible ? score < GoneCorrelation : score >= BackCorrelation;
            if (flips && entry.Streak == 0) entry.Since = Math.Max(entry.SeenAt, time - FrameGapMs);
            entry.Streak = flips ? entry.Streak + 1 : 0;
            entry.SeenAt = time;
            kept[key] = entry;
            looks.Add(new Look(key, entry, measured, Deviation(now), entry.Visible && score < GoneCorrelation));
            result.Add(entry.Visible);
        }
        // 2. "Ekranı çevir": başvuru izi yazılı görünür öğelerin çoğunluğu ~1 sn bozuk kaldıysa sayfa değişti.
        int voters = 0, settled = 0;
        for (var index = 0; index < Math.Min(oneShot, looks.Count); index++)
        {
            if (looks[index] is not { } look || !look.Entry.Visible || look.Entry.FlatReference) continue;
            voters++;
            if (look.Bad && look.Entry.Lasted(OneShotSettleMs, time)) settled++;
        }
        var pageGone = voters > 0 && settled * 2 > voters;
        // 3. Kararlar.
        for (var index = 0; index < looks.Count; index++)
        {
            if (looks[index] is not { } look) continue;
            var entry = look.Entry;
            string? kind = null;
            if (entry.Visible)
            {
                if (index < oneShot)
                {
                    if (!pageGone || !look.Bad) continue;
                    kind = $"çoğunluk {settled}/{voters}, {entry.Span(time)}";
                }
                // Yazı silindi (iz düz) ya da yerinde bambaşka yazı var: beklemeden, bu karede kalkar.
                else if ((look.Score ?? 0) < InstantCorrelation) kind = "anlık";
                else if (entry.Lasted(SettleMs, time)) kind = $"yerleşik, {entry.Span(time)}";
                else continue;
            }
            else if (!entry.Lasted(SettleMs, time)) continue;
            entry.Visible = !entry.Visible;
            entry.Streak = 0;
            result[index] = entry.Visible;
            reasons[index] = Note(kind, look.Score, look.Deviation);
        }
        entries = kept;
        Reasons = reasons;
        return result;
    }

    /// <summary>Öğenin özgün yazısı kalktı mı (son karede yok sayıldı).</summary>
    public bool Hidden(ScreenTranslation.Item item) => Tracks(item) && entries.TryGetValue(Key(item), out var entry) && !entry.Visible;

    /// <summary>
    /// Kutunun izi: kutu <see cref="Cols"/> x <see cref="Rows"/> ızgaraya bölünür, her hücrenin ortalama parlaklığı (Mac'teki
    /// küçültmeyle aynı; hücrenin tek orta pikseli ince yazıyı ıskalayıp izi düz gösteriyordu). Büyük hücrede en çok
    /// <see cref="CellSamples"/> x <see cref="CellSamples"/> piksel örneklenir.
    /// </summary>
    public static IReadOnlyList<int>? Patch(Frame frame, TextBox box)
    {
        if (!frame.IsConsistent || frame.Width == 0 || frame.Height == 0) return null;
        double x0 = box.Left * frame.Width, y0 = box.Top * frame.Height;
        double w = (box.Right - box.Left) * frame.Width, h = (box.Bottom - box.Top) * frame.Height;
        if (w < 2 || h < 2) return null;
        var values = new int[Cols * Rows];
        Func<int, int, int> luma = (x, y) =>
        {
            var p = (y * frame.Stride) + (x * 4);
            return ((frame.Pixels[p + 2] * 299) + (frame.Pixels[p + 1] * 587) + (frame.Pixels[p] * 114)) / 1000;
        };
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Cols; c++)
                values[(r * Cols) + c] = Cell(x0 + (c * w / Cols), y0 + (r * h / Rows), w / Cols, h / Rows, frame.Width, frame.Height, luma);
        return values;
    }

    /// <summary>
    /// Hücrenin (sol üst <paramref name="left"/>, <paramref name="top"/>; boyu <paramref name="width"/> x
    /// <paramref name="height"/> piksel) ortalama parlaklığı: hücre en çok <see cref="CellSamples"/> x <see cref="CellSamples"/>
    /// eşit aralıklı noktadan örneklenir (Android ScreenPresence.cell aynı).
    /// </summary>
    internal static int Cell(double left, double top, double width, double height, int frameWidth, int frameHeight, Func<int, int, int> luma)
    {
        var nx = Math.Clamp((int)Math.Ceiling(width), 1, CellSamples);
        var ny = Math.Clamp((int)Math.Ceiling(height), 1, CellSamples);
        long sum = 0;
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
            {
                var x = Math.Clamp((int)(left + ((i + 0.5) * width / nx)), 0, frameWidth - 1);
                var y = Math.Clamp((int)(top + ((j + 0.5) * height / ny)), 0, frameHeight - 1);
                sum += luma(x, y);
            }
        return (int)(sum / (nx * ny));
    }

    public void Reset()
    {
        entries = [];
        Reasons = new Dictionary<int, string>();
    }
}

// SPDX-License-Identifier: AGPL-3.0-only

using System.Threading;

namespace CouchSubs.Core;

/// <summary>
/// On dakikada bir altyazı günlüğüne bellek dökümü (CS-ESXRNP, CS-U6WG2E; iPhone/Mac ve Android "bellek dökümü:" satırının
/// Windows karşılığı): sürecin çalışma kümesi, özel belleği, yönetilen yığını, yazı tanımaya verilen okumalar ve uygulamanın
/// kendi hafızalarının eleman sayıları. Uzun oturumda sınırsız büyüyen bir yapı varsa dökümlerde görünür. Davranış değişmez.
/// </summary>
public static class MemoryBreakdown
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private static long reads;
    private static long pixels;

    /// <summary>Yazı tanımaya bir kare verildi (Windows OCR / Paddle; okuma başına bir kez).</summary>
    public static void NoteRead(int width, int height)
    {
        Interlocked.Increment(ref reads);
        Interlocked.Add(ref pixels, (long)Math.Max(0, width) * Math.Max(0, height));
    }

    /// <summary>Süreç başından beri yazı tanımaya verilen okuma sayısı ve toplam megapiksel.</summary>
    public static (long Count, long Megapixels) TextReads => (Interlocked.Read(ref reads), Interlocked.Read(ref pixels) / 1_000_000);

    /// <summary>
    /// "bellek dökümü: çalışma kümesi 900 MB; özel 700 MB; yönetilen 120 MB; yazı tanıma 18250 okuma (21400 MP); hafızalar:
    /// ek alan durumu 12, satır kipi 340". Bilinmeyen parça yazılmaz.
    /// </summary>
    public static string Line(long workingSetMb, long? privateMb, long? managedMb, (long Count, long Megapixels)? textReads,
                              IReadOnlyList<(string Name, int Count)> counts)
    {
        var parts = new List<string> { $"bellek dökümü: çalışma kümesi {workingSetMb} MB" };
        if (privateMb is { } priv) parts.Add($"özel {priv} MB");
        if (managedMb is { } managed) parts.Add($"yönetilen {managed} MB");
        if (textReads is { } text) parts.Add($"yazı tanıma {text.Count} okuma ({text.Megapixels} MP)");
        if (counts.Count > 0) parts.Add("hafızalar: " + string.Join(", ", counts.Select(item => $"{item.Name} {item.Count}")));
        return string.Join("; ", parts);
    }
}

// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using System.Text;

namespace CouchSubs.Core;

/// <summary>Bir çökme özeti (yalnız metin; döküm değil).</summary>
public sealed record CrashSummary(string Name, DateTime Date, string Text);

/// <summary>
/// "Günlüğü gönder" paketinin "=== çökme özetleri ===" bölümü: %LOCALAPPDATA%\CouchSubs\cokme altındaki çökme özetleri
/// (<see cref="CrashRecords"/>; couchsubs_native.dll'in ve Windows olay günlüğünden kurulan .txt özetler). Küçük dökümler
/// (.dmp) gönderilmez. Son 7 günün en yeni 5 özeti, her biri en çok 64 KB (büyükse başı ve sonu kalır), günlüklerle aynı
/// maskelemeyle (<see cref="LogShare.Redact"/>) eklenir. Mac/iPhone core CrashSummaries.swift ve Android CrashSummaries.kt
/// ile aynı biçim; üçü de ortak deneme dosyası crash-section.json ile sınanır.
/// </summary>
public static class CrashSummaries
{
    public const string Header = "=== çökme özetleri ===";
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    public const int MaxCount = 5;
    public const int MaxBytes = 64 * 1024;
    /// <summary>Okunan en büyük dosya boyu (kırpmadan önce).</summary>
    private const int MaxReadBytes = 1 << 20;

    /// <summary>Bölümün metni: başlık, sonra her özet "--- ad (yyyy-MM-dd HH:mm) ---" satırıyla, en yenisi başta.</summary>
    public static string Section(IEnumerable<CrashSummary> summaries, DateTime now, int maxCount = MaxCount, int maxBytes = MaxBytes)
    {
        var chosen = summaries
            .Where(s => now - s.Date <= MaxAge)
            .OrderByDescending(s => s.Date)
            .ThenByDescending(s => s.Name, StringComparer.Ordinal)
            .Take(maxCount)
            .ToList();
        if (chosen.Count == 0) return Header + "\n\n(son 7 günde çökme özeti yok)";
        var parts = new List<string> { Header };
        foreach (var summary in chosen)
        {
            var body = summary.Text.Replace("\r\n", "\n").TrimEnd('\n');
            body = body.Length == 0 ? "(boş)" : Clip(LogShare.Redact(body), maxBytes);
            parts.Add($"--- {summary.Name} ({summary.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}) ---\n{body}");
        }
        return string.Join("\n\n", parts);
    }

    /// <summary>
    /// <paramref name="maxBytes"/>'ı (UTF-8) aşan metnin baştan 5/8'i ve sondan 1/4'ü kadar bütün satırı kalır; arası tek
    /// satırla belirtilir. Özetin başında hata kodu ve yığın, sonunda son günlük satırları ve Windows'un kaydı durur.
    /// </summary>
    public static string Clip(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
        var lines = text.Split('\n');
        int headBudget = maxBytes * 5 / 8, tailBudget = maxBytes / 4;
        int head = 0, used = 0;
        while (head < lines.Length && used + Encoding.UTF8.GetByteCount(lines[head]) + 1 <= headBudget)
            used += Encoding.UTF8.GetByteCount(lines[head++]) + 1;
        var last = lines.Length - 1;
        used = 0;
        while (last >= head && used + Encoding.UTF8.GetByteCount(lines[last]) + 1 <= tailBudget)
            used += Encoding.UTF8.GetByteCount(lines[last--]) + 1;
        return string.Join("\n", lines[..head].Append($"… ({last + 1 - head} satır atlandı) …").Concat(lines[(last + 1)..]));
    }

    /// <summary>
    /// Klasördeki son 7 günün özetleri (cokme-*.txt; zaman özetin "Zaman:" satırından, yoksa dosyanın değişme anından).
    /// Kullanıcı klasörünün yolu ve kullanıcı adı çıkarılır (<see cref="CrashRecords.Sanitize"/>). Okunamayan atlanır.
    /// </summary>
    public static IReadOnlyList<CrashSummary> Load(string folder, DateTime now, string? userProfile = null, string? userName = null)
    {
        if (!Directory.Exists(folder)) return [];
        userProfile ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        userName ??= Environment.UserName;
        var result = new List<CrashSummary>();
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder, CrashRecords.Prefix + "*.txt").ToList(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
        foreach (var file in files)
        {
            try
            {
                if (now - File.GetLastWriteTime(file) > MaxAge) continue;
                var date = CrashRecords.Parse(file)?.Time ?? File.GetLastWriteTime(file);
                result.Add(new CrashSummary(Path.GetFileName(file), date, CrashRecords.Sanitize(Read(file), userProfile, userName)));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Yazılmakta olan ya da kilitli özet atlanır.
            }
        }
        return result;
    }

    // --- Önceki oturum beklenmedik bitti ---

    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";
    /// <summary>Satırın en uzun hâli (karakter).</summary>
    public const int LastLineLength = 200;

    /// <summary>
    /// Önceki oturum (Windows/Mac: uygulamanın çalışması; iPhone/Android: çeviri oturumu) olağan biçimde kapanmadıysa
    /// açılışta günlüğe yazılan satır. Dört platformda aynı biçim (unexpected-end.json):
    /// "önceki oturum beklenmedik bitti: başlangıç 2026-11-30 11:42:01, süre 6 sn, son satır: [2026-11-30 11:42:07] …".
    /// Yerel işleyicinin yakalayamadığı kapanışlar (__fastfail, yığın taşması, dışarıdan sonlandırma, sürücü) da böylece
    /// günlükte görünür; son satır sürecin nerede durduğunu gösterir.
    /// </summary>
    public static string UnexpectedEndLine(DateTime started, DateTime? lastAt, string? lastLine)
    {
        var head = $"önceki oturum beklenmedik bitti: başlangıç {started.ToString(TimeFormat, CultureInfo.InvariantCulture)}";
        if (lastAt is not { } at || lastLine is null) return head + ", süre bilinmiyor, son satır yok";
        var line = lastLine.Length > LastLineLength ? lastLine[..(LastLineLength - 1)] + "…" : lastLine;
        if (at < started) return head + $", süre bilinmiyor, son satır (oturumdan önce): {line}";
        var seconds = (long)(at - started).TotalSeconds;
        var duration = seconds < 120 ? $"{seconds} sn" : $"{seconds / 60} dk {seconds % 60} sn";
        return head + $", süre {duration}, son satır: {line}";
    }

    /// <summary>
    /// Günlükte <paramref name="before"/> anına kadarki son zamanlı satır ("[yyyy-AA-gg SS:dd:ss…" ile başlayan; salise
    /// sayılmaz, eşit zamanda sonraki satır). Yoksa null.
    /// </summary>
    public static (DateTime At, string Line)? LastLogLine(IEnumerable<string> lines, DateTime before)
    {
        (DateTime, string)? found = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 20 || line[0] != '[') continue;
            if (!DateTime.TryParseExact(line.AsSpan(1, 19), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
            if (time <= before && (found is null || time >= found.Value.Item1)) found = (time, line);
        }
        return found;
    }

    private static string Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[(int)Math.Min(stream.Length, MaxReadBytes)];
        stream.ReadExactly(buffer);
        return Encoding.UTF8.GetString(buffer).Replace("\0", "");
    }
}

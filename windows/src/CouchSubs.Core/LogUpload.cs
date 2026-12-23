// SPDX-License-Identifier: AGPL-3.0-only

using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CouchSubs.Core;

/// <summary>Sunucunun yanıtı.</summary>
public enum LogUploadStatus { Sent, RateLimited, TooLarge, Failed }

/// <summary>"Günlüğü gönder"in sonucu; <see cref="Code"/> yalnız gönderildiyse dolu.</summary>
public sealed record LogUploadOutcome(LogUploadStatus Status, string? Code = null)
{
    public static readonly LogUploadOutcome Failed = new(LogUploadStatus.Failed);
}

/// <summary>
/// "Günlüğü gönder" (üst çubukta Günlüğü Kopyala'nın yanında; Mac core/LogUpload.swift, Android core/LogUpload.kt ile aynı
/// kurallar): maskelenmiş günlük metni (<see cref="LogShare.Combined"/>) gzip'lenip CouchSubs günlük sunucusuna
/// (server/logs) gönderilir; sunucu kısa bir kod döner (CS-7F3K9Q). Günlük 30 gün sonra silinir. Kimlik, IP ya da hesap
/// bilgisi gönderilmez; yalnız platform ve sürüm başlıkta gider. Yanıtlar ortak deneme dosyası log-upload.json ile sınanır.
/// </summary>
public static class LogUpload
{
    /// <summary>Sunucu adresi (havuzun yanında); denemede <c>COUCHSUBS_LOGS_URL</c> ile değişir.</summary>
    public static readonly Uri DefaultEndpoint = new("https://logs.invalid/v1/logs");

    /// <summary>Sunucunun kabul ettiği en büyük sıkıştırılmış gövde.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly Regex CodePattern = new("^CS-[ABCDEFGHJKMNPQRSTUVWXYZ23456789]{6}$", RegexOptions.CultureInvariant);

    public static Uri Endpoint =>
        Uri.TryCreate(Environment.GetEnvironmentVariable("COUCHSUBS_LOGS_URL"), UriKind.Absolute, out var url) ? url : DefaultEndpoint;

    /// <summary>RFC 1952 gzip.</summary>
    public static byte[] Compress(string text)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(text));
        return output.ToArray();
    }

    /// <summary>Gönderilecek istek: POST, <c>application/gzip</c>, platform ("windows") ve sürüm başlıkta.</summary>
    public static HttpRequestMessage Request(byte[] body, string platform, string version, Uri? url = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url ?? Endpoint) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/gzip");
        request.Headers.TryAddWithoutValidation("X-CouchSubs-Platform", platform);
        request.Headers.TryAddWithoutValidation("X-CouchSubs-Version", version);
        return request;
    }

    /// <summary>201 ve geçerli kod → gönderildi; 429 → sınır; 413 → büyük; gerisi hata.</summary>
    public static LogUploadOutcome Outcome(int status, string body)
    {
        if (status is >= 200 and <= 299)
        {
            try
            {
                using var json = JsonDocument.Parse(body);
                if (json.RootElement.ValueKind == JsonValueKind.Object
                    && json.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                    && code.GetString() is { } value && CodePattern.IsMatch(value))
                    return new LogUploadOutcome(LogUploadStatus.Sent, value);
            }
            catch (JsonException)
            {
            }
            return LogUploadOutcome.Failed;
        }
        return status switch
        {
            429 => new LogUploadOutcome(LogUploadStatus.RateLimited),
            413 => new LogUploadOutcome(LogUploadStatus.TooLarge),
            _ => LogUploadOutcome.Failed,
        };
    }

    /// <summary>Metni (zaten maskelenmiş) sıkıştırıp gönderir; ağ hatası <see cref="LogUploadStatus.Failed"/> olur.</summary>
    public static async Task<LogUploadOutcome> SendAsync(string text, string platform, string version, Uri? url = null,
        HttpMessageHandler? handler = null, CancellationToken cancellation = default)
    {
        var body = Compress(text);
        if (body.Length > MaxBytes) return new LogUploadOutcome(LogUploadStatus.TooLarge);
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = TimeSpan.FromSeconds(60);
        try
        {
            using var request = Request(body, platform, version, url);
            using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
            var reply = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            return Outcome((int)response.StatusCode, reply);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or IOException)
        {
            return LogUploadOutcome.Failed;
        }
    }
}

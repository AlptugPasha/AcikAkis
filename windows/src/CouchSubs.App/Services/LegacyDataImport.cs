// SPDX-License-Identifier: AGPL-3.0-only

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CouchSubs.Core;

namespace CouchSubs.App.Services;

/// <summary>
/// AçıkAkış ilk açılışta kurulu CouchSubs'ın verisini (%LOCALAPPDATA%\CouchSubs) kendi klasörüne (%LOCALAPPDATA%\AcikAkis)
/// KOPYALAR: ayarlar, geçmiş, oyun paketleri, çeviri modelleri, çeviri önbellekleri ve CUDA çalışma dosyaları. Kaynak
/// klasöre hiçbir şey yazılmaz, hiçbir şey silinmez. Şifreli anahtar dosyası (secure.dat; Gemini anahtarı gibi) okunmaz ve
/// kopyalanmaz: anahtarlar AçıkAkış'ta yeniden girilir. Günlükler, çökme kayıtları, tarayıcı verisi, adb ve sunucu kimliği de
/// kopyalanmaz. Görüntü kaynağı "PS5 bağlantısı" yapılır (AçıkAkış oyunu kendi penceresinde oynatır).
/// </summary>
internal static class LegacyDataImport
{
    private static readonly string[] Files = ["history.json", "pool.json", "ui.json", "packs-remote.json"];
    private static readonly string[] Folders = ["packs", "models", "translations", "covers", "glossary", "cuda-12.8"];
    internal const string MarkerName = "couchsubs-aktarimi.txt";

    /// <summary>Gerekirse aktarır; ne yapıldığını tek satırla döner (aktarma yoksa null).</summary>
    public static string? Run() => Run(AppDataPaths.LegacyRoot, AppDataPaths.RealRoot);

    internal static string? Run(string source, string target)
    {
        var marker = Path.Combine(target, MarkerName);
        if (File.Exists(marker) || !Directory.Exists(source)) return null;
        // AçıkAkış zaten kendi ayarlarıyla kullanıldıysa üzerine yazılmaz.
        if (File.Exists(Path.Combine(target, "settings.json")))
        {
            WriteMarker(marker, "AçıkAkış'ın kendi ayarları vardı; CouchSubs verisi aktarılmadı.");
            return null;
        }
        Directory.CreateDirectory(target);
        var copied = 0;
        long bytes = 0;
        var settings = Path.Combine(source, "settings.json");
        if (File.Exists(settings))
        {
            File.WriteAllText(Path.Combine(target, "settings.json"), ConvertSettings(File.ReadAllText(settings)));
            copied++;
        }
        foreach (var name in Files)
        {
            var from = Path.Combine(source, name);
            var to = Path.Combine(target, name);
            if (!File.Exists(from) || File.Exists(to)) continue;
            File.Copy(from, to);
            copied++;
            bytes += new FileInfo(to).Length;
        }
        foreach (var name in Folders)
        {
            var from = Path.Combine(source, name);
            if (Directory.Exists(from)) CopyTree(from, Path.Combine(target, name), ref copied, ref bytes);
        }
        var line = $"CouchSubs verisi aktarıldı: {copied} dosya, {bytes / (1024 * 1024)} MB ({DateTime.Now:yyyy-MM-dd HH:mm}). " +
                   "Kaynak klasöre dokunulmadı; şifreli anahtarlar (secure.dat) aktarılmadı.";
        WriteMarker(marker, line);
        return line;
    }

    /// <summary>Ayar dosyası: görüntü kaynağı PS5 bağlantısı (AçıkAkış oyunu kendi penceresinde gösterir); gerisi aynen.</summary>
    internal static string ConvertSettings(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) return json;
            root["FrameSource"] = 0;
            // Pencereden okurken kaydedilen oyun alanı profilleri ("gta 6|window") PS5 bağlantısında "|stream" anahtarıyla
            // aranır: aynı alanların akış kopyası eklenir (asıl profil korunur).
            if (root["AreaProfiles"] is JsonArray profiles)
            {
                var keys = profiles.OfType<JsonObject>().Select(p => (string?)p["Key"]).Where(k => k is not null).ToHashSet();
                foreach (var profile in profiles.OfType<JsonObject>().ToList())
                {
                    if ((string?)profile["Key"] is not { } key || !key.EndsWith("|window", StringComparison.Ordinal)) continue;
                    var stream = key[..^"|window".Length] + "|stream";
                    if (keys.Contains(stream)) continue;
                    var copy = (JsonObject)profile.DeepClone();
                    copy["Key"] = stream;
                    profiles.Add(copy);
                    keys.Add(stream);
                }
            }
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static void CopyTree(string from, string to, ref int copied, ref long bytes)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var destination = Path.Combine(to, Path.GetFileName(file));
            if (File.Exists(destination)) continue;
            try
            {
                File.Copy(file, destination);
                copied++;
                bytes += new FileInfo(destination).Length;
            }
            catch (IOException) { /* kilitli dosya: atlanır, uygulama gerekirse yeniden indirir */ }
            catch (UnauthorizedAccessException) { }
        }
        foreach (var folder in Directory.EnumerateDirectories(from))
            CopyTree(folder, Path.Combine(to, Path.GetFileName(folder)), ref copied, ref bytes);
    }

    private static void WriteMarker(string marker, string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, line + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

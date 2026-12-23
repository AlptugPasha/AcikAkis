// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Uygulamanın yerel veri klasörü (%LOCALAPPDATA%\CouchSubs): günlükler (altyazi.log, remoteplay.log, tvinstall.log),
/// geçmiş, sözlük, paketler, kapaklar. Testler bunu süreç başına geçici bir klasöre yönlendirir (her test derlemesinin
/// TestDataRedirect modül başlatıcısı): önceden Mac'te testlerin "paket 0.6.1", "Kayıtlı anahtar reddedildi" gibi sahte
/// satırları kullanıcının gerçek tvinstall.log'una karışıyordu; Windows'ta da aynısı olmasın.
/// </summary>
public static class AppDataPaths
{
    /// <summary>AçıkAkış'ın veri klasörünün adı (%LOCALAPPDATA%\AcikAkis). Kurulu CouchSubs'ın klasörüne dokunulmaz.</summary>
    public const string FolderName = "AcikAkis";

    /// <summary>Kullanıcının gerçek klasörü.</summary>
    public static string RealRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);

    /// <summary>Kurulu CouchSubs'ın klasörü: ilk açılışta yalnız okunur, ayar ve paketler buradan kopyalanır.</summary>
    public static string LegacyRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CouchSubs");

    private static string? redirected;

    /// <summary>Yazılan klasör: testlerde geçici klasör, uygulamada gerçek klasör.</summary>
    public static string Root => redirected ?? RealRoot;

    public static bool IsRedirected => redirected is not null;

    /// <summary>Testler için: bundan sonra bütün yerel dosyalar <paramref name="root"/> altına yazılır.</summary>
    public static void RedirectForTests(string root)
    {
        Directory.CreateDirectory(root);
        redirected = root;
    }

    /// <summary>Test başına (süreç başına) yeni bir geçici klasör.</summary>
    public static string NewTestRoot() =>
        Path.Combine(Path.GetTempPath(), "CouchSubsTests", $"{Environment.ProcessId}-{Guid.NewGuid():N}");
}

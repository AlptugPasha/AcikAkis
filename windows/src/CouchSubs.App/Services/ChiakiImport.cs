// SPDX-License-Identifier: AGPL-3.0-only

using System.IO;
using CouchSubs.RemotePlay;
using CouchSubs.Shell;
using Microsoft.Win32;

namespace CouchSubs.App.Services;

/// <summary>
/// AçıkAkış: chiaki-ng'de kayıtlı PS5'i (HKCU\Software\Chiaki\Chiaki › registered_hosts) yalnız OKUYARAK AçıkAkış'ın kendi
/// şifreli deposuna (DPAPI, secure.dat) yazar; PS5'i yeniden eşlemek gerekmez. chiaki-ng'nin ayarlarına hiçbir şey yazılmaz.
/// Kayıt anahtarları hiçbir günlüğe, ekrana ya da dosyaya düz metin olarak yazılmaz; günlükte yalnız PS5'in adı görünür.
/// </summary>
/// <remarks>
/// chiaki-ng (Qt QSettings) bayt dizilerini "@ByteArray(...)" metni olarak saklar; kayıt defterinde bu metin ya düz dize ya da
/// (sıfır bayt içeriyorsa) UTF-16 REG_BINARY olarak durur. Her karakterin kodu bir bayttır (Latin-1). Yerel ağdaki oturum için
/// PSN hesap kimliği gerekmez (libchiaki yalnız internet üzerinden bağlantıda kullanır); chiaki-ng'de yoksa sıfır yazılır.
/// Adres kayıtta tutulmaz: PS5 ağda MAC adresiyle (host-id) bulunur, bulunamazsa genel yayın adresi yazılır ve ilk
/// bağlantıda ağda aranır (ConsoleFinder).
/// </remarks>
internal static class ChiakiImport
{
    private const string RegistryPath = @"Software\Chiaki\Chiaki";
    /// <summary>PS5 ağda bulunamazsa geçici adres (ilk bağlantıda ağ taranır).</summary>
    private const string BroadcastAddress = "255.255.255.255";

    /// <summary>AçıkAkış'ta kayıtlı PS5 yoksa chiaki-ng'dekini aktarır. Aktarılan PS5'in adı ya da null.</summary>
    public static string? Run(IAppStore store)
    {
        if (store.Load<RegisteredConsole>(StoreKeys.Console) is not null) return null;
        RegisteredConsole? console;
        try { console = ReadFirstPs5(); }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
        if (console is null) return null;
        console = Locate(console);
        store.Save(StoreKeys.Console, console);
        if (store.Load<byte[]>(StoreKeys.AccountId) is not { Length: 8 })
            store.Save(StoreKeys.AccountId, new byte[8]);
        store.Save(StoreKeys.ConsoleKind, GameConsoleKind.PlayStation);
        store.Save(StoreKeys.SetupComplete, true);
        return console.Name;
    }

    /// <summary>chiaki-ng'nin ilk PS5 kaydı (yoksa ilk PS4 kaydı).</summary>
    private static RegisteredConsole? ReadFirstPs5()
    {
        using var hosts = Registry.CurrentUser.OpenSubKey(RegistryPath + @"\registered_hosts");
        if (hosts is null) return null;
        RegisteredConsole? fallback = null;
        foreach (var name in hosts.GetSubKeyNames().OrderBy(n => int.TryParse(n, out var i) ? i : int.MaxValue))
        {
            using var host = hosts.OpenSubKey(name);
            if (host is null) continue;
            var registKey = ByteArray(host.GetValue("rp_regist_key"));
            var morning = ByteArray(host.GetValue("rp_key"));
            if (registKey is null || morning is null || morning.Length != 16) continue;
            var mac = ByteArray(host.GetValue("server_mac"));
            var nickname = host.GetValue("server_nickname") as string ?? "";
            var target = host.GetValue("target") is int value ? value : ConsoleTarget.Ps5V1;
            var console = new RegisteredConsole(BroadcastAddress, nickname.Trim(), Padded(registKey), morning,
                                                mac is { Length: >= 6 } ? Convert.ToHexString(mac.AsSpan(0, 6)) : null, target);
            if (console.Kind == ConsoleKind.PS5) return console;
            fallback ??= console;
        }
        return fallback;
    }

    /// <summary>PS5 ağda (kimliğiyle ya da adıyla) aranır; bulunursa adresi yazılır.</summary>
    private static RegisteredConsole Locate(RegisteredConsole console)
    {
        try
        {
            var found = ConsoleFinder.LiveDiscover(null, console.Kind);
            if (ConsoleIdentity.PickMoved(found, console) is { } match)
                return ConsoleIdentity.Updated(console, match) ?? console;
        }
        catch (Exception error) when (error is InvalidOperationException or System.Net.Sockets.SocketException or DllNotFoundException)
        {
        }
        return console;
    }

    private static byte[] Padded(byte[] key)
    {
        var padded = new byte[16];
        Array.Copy(key, padded, Math.Min(16, key.Length));
        return padded;
    }

    /// <summary>QSettings'in "@ByteArray(...)" değeri (dize ya da UTF-16 REG_BINARY) → baytlar.</summary>
    internal static byte[]? ByteArray(object? value)
    {
        var text = value switch
        {
            string s => s,
            byte[] b => System.Text.Encoding.Unicode.GetString(b),
            _ => null,
        };
        if (text is null) return null;
        text = text.TrimEnd('\0');
        const string prefix = "@ByteArray(";
        if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(')')) return null;
        var inner = text[prefix.Length..^1];
        var bytes = new byte[inner.Length];
        for (var i = 0; i < inner.Length; i++)
        {
            if (inner[i] > 0xFF) return null;
            bytes[i] = (byte)inner[i];
        }
        return bytes;
    }
}

// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Shell;

/// <summary>
/// Android 11 ve sonrasının "Kablosuz hata ayıklama"sıyla kurulum isteği (#1433): TV'nin Kablosuz hata ayıklama ekranında
/// yazan "IP adresi ve bağlantı noktası" ve ilk kurulumda "Cihazı eşleme koduyla eşle" penceresinin portu ile 6 haneli kod.
/// Daha önce eşlenmiş TV'de kod boş bırakılır. Port yazılmazsa (<see cref="Port"/> 0) ağda aranır (<see cref="ResolvePortAsync"/>).
/// </summary>
/// <param name="Host">TV'nin adresi.</param>
/// <param name="Port">Kablosuz hata ayıklamanın bağlantı portu (TV her açılışta değiştirebilir); 0: formda yazılmadı.</param>
/// <param name="PairPort">Eşleme penceresinin portu; kod yoksa null.</param>
/// <param name="Code">Eşleme kodu (yalnız rakamlar); daha önce eşlendiyse null.</param>
public sealed record AndroidWireless(string Host, int Port, int? PairPort = null, string? Code = null)
{
    /// <summary>Eşleme kodu ile mi (ilk kurulum)?</summary>
    public bool Pairs => PairPort is not null && Code is { Length: > 0 };

    /// <summary>
    /// Bağlantı portu yok ve ağda bulunamadı. İlk gerçek kullanıcı (TCL, #1433) yalnız IP yazmış, portu TV'nin "Hakkında"
    /// sayfasında aramıştı; metin portun TV'de tam nerede yazdığını ve eşleme penceresindekinin farklı olduğunu söyler.
    /// </summary>
    public const string NeedPortMessage =
        "Port missing. On the TV, open Settings › Developer options › Wireless debugging and type the “IP address & Port” line at the top of that screen (e.g. 192.168.1.13:41234). The IP address & Port in the “Pair device with pairing code” window is a different one.";

    /// <summary>Eşleme yapıldı ama bağlantı portu yok ve ağda bulunamadı: kod boşa gitmedi, yalnız port istenir.</summary>
    public const string PairedNeedPortMessage =
        "Paired; the code isn't needed again. The port is missing, though: on the TV, open Settings › Developer options › Wireless debugging, type the “IP address & Port” line at the top of that screen (e.g. 192.168.1.13:41234) and try again with the code empty.";

    /// <summary>Kod yazılmış ama eşleme penceresinin adresi (portu) yok.</summary>
    public const string NeedPairPortMessage =
        "Next to the code, type the “IP address & Port” from the “Pair device with pairing code” window too (e.g. 192.168.1.13:37099).";

    /// <summary>Kod 6 haneli değil.</summary>
    public const string NeedCodeMessage = "The pairing code has 6 digits. Type the code shown in the TV's pairing window.";

    /// <summary>
    /// Formdaki üç alan → istek; olmazsa kullanıcıya gösterilecek metnin anahtarı (çeviri kataloğunda). Adreste port yoksa
    /// istek <see cref="Port"/> 0 ile döner (port ağda aranır). Mac'teki AndroidWireless.parse ve telefonlardaki kurulum
    /// ekranıyla aynı kural.
    /// </summary>
    public static (AndroidWireless? Request, string? Problem) Parse(string address, string pairAddress, string code)
    {
        if (Address(address) is not { } target) return (null, NeedPortMessage);
        var digits = new string([.. code.Where(char.IsAsciiDigit)]);
        if (digits.Length == 0) return (new AndroidWireless(target.Host, target.Port), null);
        if (digits.Length != 6) return (null, NeedCodeMessage);
        // Eşleme penceresinin adresinde yalnız port yazıldıysa TV'nin adresi kullanılır.
        var pair = int.TryParse(pairAddress.Trim(), out var onlyPort) && onlyPort is > 0 and <= 65535
            ? (target.Host, onlyPort) : Address(pairAddress);
        if (pair is not { } window || window.Port <= 0) return (null, NeedPairPortMessage);
        // Eşleme penceresi ve bağlantı aynı TV'dedir (TV'nin iki adresi olsa da bağlantı adresi kullanılır).
        return (new AndroidWireless(target.Host, target.Port, window.Port, digits), null);
    }

    /// <summary>
    /// Bağlantı portu formda yoksa: önce ağda (mDNS, <c>_adb-tls-connect._tcp</c>) aranır. Bulunamazsa ve kod yazıldıysa
    /// eşleme yine yapılır (kod tek kullanımlık; boşa gitmesin), sonra bir kez daha aranır; yine yoksa yalnız port istenir.
    /// Kod da yoksa port istenir. Eşleme hatası çağırana fırlar. Mac'teki AndroidWireless.resolvePort ve telefonlardaki
    /// AdbMode.resolvePort ile aynı sıra.
    /// </summary>
    public static async Task<(AndroidWireless? Request, string? Problem)> ResolvePortAsync(AndroidWireless request,
        Func<string, Task<int?>> discover, Func<AndroidWireless, Task> pair)
    {
        if (request.Port > 0) return (request, null);
        if (await discover(request.Host) is int found && found > 0) return (request with { Port = found }, null);
        if (!request.Pairs) return (null, NeedPortMessage);
        await pair(request);
        // Eşleşme yapıldı: kurulum kodsuz sürer.
        if (await discover(request.Host) is int after && after > 0) return (new AndroidWireless(request.Host, after), null);
        return (null, PairedNeedPortMessage);
    }

    /// <summary>"192.168.1.20:41235" → (host, port); port yoksa 0. Geçersizse null (TvInstall'daki AdbWireless.ParseAddress ile aynı).</summary>
    public static (string Host, int Port)? Address(string text)
    {
        // Türkçe klavyeyle yazılan virgüller ("192,168,1,13") noktaya döner (telefonlardaki parseAddress gibi).
        var trimmed = text.Trim().Replace(',', '.');
        if (trimmed.Length == 0) return null;
        var colon = trimmed.LastIndexOf(':');
        if (colon < 0 || trimmed.Count(c => c == ':') != 1) return IsHost(trimmed) ? (trimmed, 0) : null;
        var host = trimmed[..colon];
        if (!int.TryParse(trimmed[(colon + 1)..], out var port) || port is <= 0 or > 65535 || !IsHost(host)) return null;
        return (host, port);
    }

    private static bool IsHost(string host) => host.Length > 0 && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');
}

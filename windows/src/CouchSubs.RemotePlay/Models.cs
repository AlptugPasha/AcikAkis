// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core;

namespace CouchSubs.RemotePlay;

// Remote Play katmanının uygulamaya açtığı türler (Mac'teki RemotePlay modülünün karşılıkları).

/// <param name="RunningAppTitleId">PS5'te o an çalışan uygulama (keşif yanıtındaki <c>running-app-titleid</c>); ana
/// ekranda ya da dinlenme modunda null.</param>
/// <param name="HostId">PS5'in değişmeyen kimliği (keşif yanıtındaki <c>host-id</c>, yani PS5'in MAC adresi; bkz.
/// <see cref="ConsoleIdentity.Normalized"/>). Yanıtta yoksa null.</param>
/// <param name="Target">libchiaki hedefi (<see cref="ConsoleTarget"/>): türü (PS5/PS4) ve PS4'ün sistem yazılımına göre protokol
/// sürümü. Yoksa PS5.</param>
public sealed record ConsoleInfo(string Host, string Name, bool IsAwake, string? RunningAppTitleId = null, string? RunningAppName = null,
                                 string? HostId = null, int? Target = null)
{
    public string? HostId { get; init; } = ConsoleIdentity.Normalized(HostId);

    /// <summary>Konsolun türü (hedef bilinmiyorsa PS5).</summary>
    public ConsoleKind Kind => ConsoleTarget.KindOf(Target ?? ConsoleTarget.Ps5V1);
}

/// <summary>PS5'e (ya da PS4'e) kaydedilmiş bu bilgisayarın bağlantı bilgileri. Şifreli olarak saklanır.</summary>
/// <param name="RegistKey">16 baytlık kayıt anahtarı (ASCII onaltılık, sıfırla doldurulmuş).</param>
/// <param name="Morning">16 baytlık oturum anahtarı.</param>
/// <param name="HostId">PS5'in değişmeyen kimliği (keşifteki <c>host-id</c>, yani PS5'in MAC adresi). Kayıtta PS5'in
/// bildirdiği MAC'ten yazılır; eski kayıtlarda yoktur ve PS5 ilk kez adıyla bulunduğunda öğrenilir. PS5 yeni adreste bununla
/// aranır: ad değişse de, aynı adlı iki PS5 olsa da doğru PS5 bulunur.</param>
/// <param name="Target">libchiaki hedefi (<see cref="ConsoleTarget"/>): PS4 ya da PS5 ve PS4'ün protokol sürümü. PS4
/// desteğinden önceki kayıtlarda yok: PS5.</param>
public sealed record RegisteredConsole(string Host, string Name, byte[] RegistKey, byte[] Morning, string? HostId = null, int? Target = null)
{
    public string? HostId { get; init; } = ConsoleIdentity.Normalized(HostId);

    /// <summary>Kayıtlı hedef (eski kayıtta PS5).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int ConsoleTargetValue => Target ?? ConsoleTarget.Ps5V1;

    /// <summary>Konsolun türü: oturumda ps5 bayrağı, uyandırmada kapı ve aramada paket buna göre seçilir.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ConsoleKind Kind => ConsoleTarget.KindOf(ConsoleTargetValue);

    /// <summary>Uyandırma için kayıt anahtarının onaltılık değeri.</summary>
    public ulong? WakeCredential
    {
        get
        {
            var end = Array.IndexOf(RegistKey, (byte)0);
            var text = System.Text.Encoding.ASCII.GetString(RegistKey, 0, end < 0 ? RegistKey.Length : end);
            return ulong.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var value) ? value : null;
        }
    }

    public RegisteredConsole WithHost(string host) => this with { Host = host };
}

/// <summary>Bağlantının neden koptuğu; kullanıcıya anlatılabilecek biçimde.</summary>
public enum DisconnectKind
{
    Stopped,
    /// <summary>PS5 kapalı ya da uyandırılamadı.</summary>
    ConsoleAsleep,
    /// <summary>Remote Play başka bir cihazda kullanılıyor.</summary>
    InUse,
    /// <summary>PS5'in adresi oturum ya da ctrl bağlantısını (TCP 9295) reddetti: PS5 yeni uyanıyor ya da adres başka bir
    /// cihaza geçmiş. Eşleme sorunu değildir; beklenip yeniden denenir ve PS5 ağda yeniden aranır. (Xbox'ta: konsol yayını
    /// reddetti, ayrıntıda neden.)</summary>
    Refused,
    Network,
    /// <summary>PS5 bu hesap için giriş şifresi istiyor; Ayarlar'da kayıtlı şifre yok.</summary>
    LoginPasscode,
    /// <summary>Kayıtlı adreste PS5 aramaya yanıt vermedi ve oturum da açılamadı (ayrıntı: adres).</summary>
    NotFound,
    Other,
    /// <summary>PS5 oturum isteğinde kaydı kabul etmedi (0x80108b09 kayıt geçersiz, 0x80108b02 hesap tanınmıyor, 0x80108b26
    /// PS5 bu cihazın eşlemesini bulamadı).
    /// Yeniden denemek aynı yere çıkar; PS5 ikinci hesapla yeniden eşlenmelidir.</summary>
    RegistrationInvalid,
    /// <summary>PS5 Ayarlar'daki giriş şifresini kabul etmedi. Yeniden gönderilmez (yanlış şifreyle döngüye girilmez).</summary>
    LoginPasscodeIncorrect,
    /// <summary>PS5 oturum isteğini kayıt dışı bir nedenle reddetti ya da yanıtı okunamadı; libchiaki bunu yalnız
    /// "Unknown Session Request Error" diye verir (GitHub #33, #202). Ayrıntı: PS5'in "Reported Application Reason" kodu
    /// (ör. 0x80108bff; günlükte kod yoksa null).</summary>
    Rejected,
    /// <summary>PS5'teki Uzaktan Oynatma çöktü (libchiaki CHIAKI_QUIT_REASON_SESSION_REQUEST_RP_CRASH, "Remote Play on Console
    /// has crashed"). PS5 tamamen kapatılıp açılana kadar her oturum isteği aynı yanıtı alır; eskiden İngilizce metinle
    /// sonsuza kadar "Yeniden bağlanılıyor…" deneniyordu (GitHub #519). <see cref="CrashRetryLimit.MaxRetries"/> denemeden
    /// sonra durulur.</summary>
    ConsoleRemotePlayCrashed,
    /// <summary>PS5 akışı kendisi kapattı: Takion bağlantısında "disconnect" iletisi gönderdi (libchiaki
    /// STREAM_CONNECTION_REMOTE_DISCONNECTED / _REMOTE_SHUTDOWN). Ağ kopması değildir; ağ gidince PS5'ten ileti gelmez.
    /// Kullanıcılar bunu oyun sırasında PS5'te ana hesaba geçince görüyor (X, 21 Kas); eskiden Network sayılıp "kabloyla
    /// bağlayın" deniyor ve kopma görüntüyü 720p'ye düşürüyordu. Ayrıntı: PS5'in neden metni. En çok
    /// <see cref="ReconnectLimit.MaxConsoleClosedRetries"/> kez yeniden bağlanılır.</summary>
    ConsoleClosed,
    /// <summary>PS5 yeniden bağlanmadan sonra da akışı kapattı; yeniden bağlanma durduruldu (GitHub #353). Kullanıcı PS5'te
    /// CouchSubs'ın ikinci hesabıyla oynuyordur; eskiden sınırsız denenip PS5'te durmadan bildirim çıkıyordu.</summary>
    ConsoleClosedRepeatedly,
    /// <summary>Ağ kopmasından sonra PS5 <see cref="ReconnectLimit.NetworkGiveUpAfter"/> boyunca dönmedi (ya da bağlan-kop
    /// döngüsü sürdü); yeniden bağlanma durduruldu.</summary>
    ReconnectGaveUp,
    /// <summary>Hızlı ağ denemeleri tutmadı; PS5 ağa dönene kadar seyrek denenir (en çok
    /// <see cref="ReconnectLimit.NetworkGiveUpAfter"/>). Ana ekran ve TV "PS5'e ulaşılamıyor, ağa dönünce kendiliğinden
    /// bağlanacak" der (GitHub #1590, #1592).</summary>
    Unreachable,
}

/// <summary>PS5 oturum giriş şifresi (4 hane). PS5 ikinci hesapta şifre isterse Ayarlar'da kayıtlı şifre gönderilir.</summary>
public static class LoginPasscode
{
    public const int Length = 4;

    /// <summary>Boşlukları atar; tam 4 rakam değilse null.</summary>
    public static string? Normalized(string? value)
    {
        var trimmed = value?.Trim();
        return trimmed is { Length: Length } && trimmed.All(c => c is >= '0' and <= '9') ? trimmed : null;
    }

    /// <summary>Şifre isteğine yanıt: gönderilecek şifre (ASCII rakamlar, chiaki-ng'deki gibi) ya da oturumu kapatma
    /// nedeni. Şifre yoksa ya da PS5 önceki şifreyi kabul etmediyse oturum kapanır.</summary>
    public static (byte[]? Pin, DisconnectKind? Stop) Reply(string? saved, bool incorrect)
    {
        if (incorrect) return (null, DisconnectKind.LoginPasscodeIncorrect);
        return Normalized(saved) is { } pin ? (System.Text.Encoding.ASCII.GetBytes(pin), null) : (null, DisconnectKind.LoginPasscode);
    }
}

public sealed record DisconnectReason(DisconnectKind Kind, string? Detail = null);

/// <summary>PS5'in oturum isteğine verdiği, libchiaki'nin tanımadığı "RP-Application-Reason" kodları (Mac ve Android'de aynı).</summary>
public static class ApplicationReasons
{
    /// <summary>PS5'te Uzaktan Oynatma kapalı (Ayarlar > Sistem > Uzaktan Oynatma > Uzaktan Oynatmayı Etkinleştir). GitHub #9'da
    /// kullanıcı ayarı açınca düzeldi. <see cref="DisconnectKind.Rejected"/> ayrıntısında bu yazımla gelir; ayar açılınca
    /// bağlanılsın diye yeniden denenir.</summary>
    public const string RemotePlayDisabled = "0x80108b12";
}

public enum SessionPhase { Connecting, Streaming, Disconnected }

public sealed record SessionState(SessionPhase Phase, DisconnectReason? Reason = null)
{
    public static readonly SessionState Connecting = new(SessionPhase.Connecting);
    public static readonly SessionState Streaming = new(SessionPhase.Streaming);
    public static SessionState Disconnected(DisconnectKind kind, string? detail = null) => new(SessionPhase.Disconnected, new DisconnectReason(kind, detail));
}

public enum RegistrationFailure
{
    Failed,
    Canceled,
    /// <summary>PS5 hesabı tanımadı: kod, uygulamada giriş yapılan hesabın PS5 kullanıcısından alınmamış.</summary>
    WrongAccount,
    /// <summary>PS5 arama paketine yanıt vermedi: kod PS5'e hiç ulaşmadı (kapalı, başka ağda ya da Uzaktan Oynatma kapalı).</summary>
    NoAnswer,
    InUse,
    /// <summary>PS5'in Uzaktan Oynatma hizmeti hata verdi.</summary>
    ConsoleCrashed,
    /// <summary>PS5'in sistem sürümü libchiaki'nin bildiği sürümlerden farklı.</summary>
    VersionMismatch,
    /// <summary>PS5 kodu kabul etmedi (0x80108b09): kod yanlış ya da süresi dolmuş.</summary>
    WrongCode,
    /// <summary>PS5 isteği aldı ama yanıtı zamanında gelmedi (libchiaki'nin ya da bizim 30 sn'lik süremiz doldu).</summary>
    NoReply,
    /// <summary>Girilen adres çözülemedi (yanlış yazılmış IP).</summary>
    BadAddress,
    /// <summary>PS5 ağda ama aramayı reddetti: Cihazı Eşleştir ekranı açık değil, kodun süresi dolmuş ya da PS5 dinlenmede.</summary>
    PairingClosed,
    /// <summary>PS5 aramaya yanıt verdi ama eşleştirme bağlantısı (TCP 9295) açılamadı.</summary>
    ConnectFailed,
    /// <summary>Bilgisayarda yeni bağlantı için boş port ya da soket kalmadı (GitHub #590'daki şikâyet).</summary>
    NoFreePort,
}

/// <param name="reason">PS5'in bildirdiği RP-Application-Reason (ör. 0x80108b09); PS5 yanıt vermediyse null.</param>
/// <param name="detail">Kullanıcıya ve günlüğe yazılan teknik ayrıntı (PS5'in kodu ya da libchiaki'nin hata satırı).</param>
/// <summary><paramref name="console"/>: hatanın hangi konsol türüne ait olduğu (iletideki ad bununla yazılır,
/// <see cref="ConsoleNames.Label"/>); elle yazılan adreste tür bilinmiyor ve konsol hiçbir aramaya yanıt vermediyse null
/// ("Konsol yanıt vermedi", #1672).</summary>
public sealed class RegistrationException(RegistrationFailure failure, uint? reason = null, string? detail = null,
                                          ConsoleKind? console = ConsoleKind.PS5)
    : Exception($"{(console is { } kind ? kind.Name() : "Console")} registration failed: {failure} {detail}")
{
    public RegistrationFailure Failure { get; } = failure;
    public uint? Reason { get; } = reason;
    public string? Detail { get; } = detail;
    public ConsoleKind? Console { get; } = console;
}

/// <summary>PS5'e Remote Play bağlantısı (gerçekte StreamSession). Ses kapalıdır, kol girdisi gönderilmez.</summary>
public interface IStreamSession : IDisposable
{
    /// <summary>Çözülmüş kare (en çok saniyede 15). Oturumun kendi iş parçacığında çağrılır.</summary>
    event Action<Frame>? FrameReceived;
    event Action<SessionState>? StateChanged;
    /// <summary>PS5 ağda yeni bir adreste bulununca çağrılır; yeni adres kaydedilmelidir.</summary>
    event Action<RegisteredConsole>? ConsoleMoved;
    void Start();
    /// <summary>Bloklamaz: oturum arka planda kapatılır.</summary>
    void Stop();
    /// <summary>Bilgisayar uykudan uyandığında ya da ağ değiştiğinde çağrılır.</summary>
    void ReconnectNow();
    /// <summary>
    /// Oturum yeniden denemeyi kendisi bıraktı (kullanıcı durdurmadı): PS5'te Uzaktan Oynatma çöktü, kayıt ya da giriş şifresi
    /// geçersiz, Xbox denemeleri bitti. <see cref="ReconnectNow"/> artık bir şey yapmaz; uygulama yeni oturum açmalıdır
    /// (ana ekrandaki "Yeniden bağlan"; Mac, iPhone ve Android ile aynı).
    /// </summary>
    bool HasGivenUp => false;
    /// <summary>
    /// Xbox: "Xbox sesini bu bilgisayarda çal" çeviri sürerken değişti; yalnız yerel ses açılır/kısılır, Xbox'a yeni oturum
    /// açılmaz (#871; Mac, iPhone ve Android ile aynı).
    /// </summary>
    void SetPlayAudio(bool enabled) { }
    /// <summary>
    /// PS5: bağlanırken son adım; "Bağlanıyor…" 30 sn'yi geçince ana ekranda nedeni söylenir (<see cref="ConnectingHint"/>;
    /// Xbox ve pencereden okumada yok). Her iş parçacığından okunur.
    /// </summary>
    ConnectStep? LastConnectStep => null;
    /// <summary>
    /// Karelerin kopyalanma sıklığı (<see cref="FrameCadence"/>): oturum kareyi işlemciye kopyalamadan önce sorar. Okuma
    /// hattı (AppController) okuma süresini, oturum işlemci yükünü bildirir. Pencereden okuma ve Xbox kullanır; PS5'e doğrudan
    /// bağlantı (en çok saniyede 20 kare, okuma meşgulken kopyalamaz; Mac ile aynı) ve deneme kendi hızında gönderir.
    /// </summary>
    void UseCadence(FrameCadence cadence) { }
    /// <summary>PS5: çözücü kareleri reddediyor (#1803); otomatik ekran yazısı bulucusu seyrekleşir. Her iş parçacığından okunur.</summary>
    bool DecoderStrained => false;
}

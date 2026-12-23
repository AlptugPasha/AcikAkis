// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace CouchSubs.RemotePlay;

/// <summary>Kayıt aramasının (SRC2/SRC3, UDP 9295) gidiş yolu. Mac/iPhone <c>RegistSearch</c>, Android <c>RegistSearch</c> ile aynı.</summary>
public enum RegistSearch
{
    /// <summary>Konsolun adresine bağlı soketten (chiaki-ng arayüzünün varsayılanı): yanıt yalnız o adres ve kapıdan alınır.</summary>
    Direct,
    /// <summary>Konsolun adresine bağlanmamış soketten: yanıt hangi adresten gelirse alınır.</summary>
    Open,
    /// <summary>255.255.255.255'e yayın (chiaki-ng'nin elle kayıttaki yayın adresi): konsol doğrudan aramaya yanıt
    /// vermiyorsa. Kayıt isteği yanıt veren adrese gider.</summary>
    Broadcast,
}

/// <summary>Kayıt planının bir adımı: aramanın hangi hedefle (<see cref="ConsoleTarget"/>) ve hangi yoldan gideceği.</summary>
public readonly record struct SearchStep(int Target, RegistSearch Mode)
{
    public ConsoleKind Kind => ConsoleTarget.KindOf(Target);
}

public static class Registration
{
    /// <summary>libchiaki'nin CHIAKI_RP_APPLICATION_REASON_INVALID_PSN_ID değeri.</summary>
    internal const uint InvalidPsnIdReason = 0x80108b02;
    /// <summary>CHIAKI_RP_APPLICATION_REASON_REGIST_FAILED: "Regist failed, probably invalid PIN".</summary>
    private const uint RegistFailedReason = 0x80108b09;
    private const uint InUseReason = 0x80108b10;
    private const uint VersionReason = 0x80108b11;
    private const uint CrashReason = 0x80108b15;

    /// <summary>Kod PS5'e gitmeden biten aşama: arama tek UDP paketiyle yapılır, paket kaybında yeniden denemek güvenlidir.</summary>
    private const int SearchAttempts = 3;
    internal const string BroadcastHost = "255.255.255.255";
    private const string ReasonPrefix = "Reported Application Reason: ";

    /// <summary>PS5'in "Cihazı Bağla" ekranındaki 8 haneli kodla kayıt olur. Başarısızlıkta
    /// <see cref="RegistrationException"/>; iptal beklemeyi bırakır (OperationCanceledException), PS5'le
    /// konuşma kendi zaman aşımında (en çok ~30 sn) biter. <paramref name="target"/>: konsolun hedefi (<see cref="ConsoleTarget"/>,
    /// aramada bulunan <see cref="ConsoleInfo.Target"/> ya da elle eklemede seçilen tür); verilmezse adres PS5 ve PS4 aramasıyla
    /// bir kez sorulur, yanıt yoksa tür bilinmiyor sayılır ve kayıt araması iki türle denenir (#1672; eskiden PS5 sayılıyor,
    /// elle adresi yazılan PS4'e PS5 araması gidiyordu).</summary>
    public static Task<RegisteredConsole> RegisterAsync(string host, byte[] accountId, uint pin, CancellationToken ct = default, int? target = null)
    {
        if (accountId.Length != 8) throw new ArgumentException("PSN account id must be 8 bytes", nameof(accountId));
        return Task.Factory.StartNew(() => Register(host, accountId, pin, target ?? ProbeTarget(host), target is not null), CancellationToken.None,
                                     TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(ct);
    }

    /// <summary>PS5'in gösterdiği 8 haneli kodu okur. Boşluk, tire ve nokta atlanır; başka bir karakter ya da 8'den
    /// farklı hane sayısı null. Başka yazı sistemlerinin onluk rakamları da kabul edilir (Mac'teki Registration.pin).</summary>
    public static uint? ParsePin(string? text)
    {
        if (text is null) return null;
        var digits = new StringBuilder(8);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || (rune.IsBmp && "-–._".Contains((char)rune.Value))) continue;
            if (Rune.GetUnicodeCategory(rune) != System.Globalization.UnicodeCategory.DecimalDigitNumber) return null;
            digits.Append((char)('0' + (int)Rune.GetNumericValue(rune)));
        }
        return digits.Length == 8 && uint.TryParse(digits.ToString(), System.Globalization.NumberStyles.None,
                                                   System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>PS5'in bildirdiği nedenden ya da libchiaki'nin hata satırlarından kullanıcıya anlatılacak hata.</summary>
    /// <param name="errors">Kayıt sırasında libchiaki'nin yazdığı hata satırları (regist.c).</param>
    internal static RegistrationFailure FailureFrom(uint? reason, IReadOnlyList<string>? errors = null) => reason switch
    {
        InvalidPsnIdReason => RegistrationFailure.WrongAccount,
        RegistFailedReason => RegistrationFailure.WrongCode,
        InUseReason => RegistrationFailure.InUse,
        VersionReason => RegistrationFailure.VersionMismatch,
        CrashReason => RegistrationFailure.ConsoleCrashed,
        null when Any(errors, "getaddrinfo") => RegistrationFailure.BadAddress,
        // Hata nedenini (WSA kodu) libchiaki yaması yazar (third-party/patches/chiaki-regist-connect-retry.patch).
        null when Any(errors, "send search", "for search", "Regist connect failed", "search response")
                  && Any(errors, NoFreePortErrors) => RegistrationFailure.NoFreePort,
        // PS5 aramayı reddetti (Windows'ta ICMP "port kapalı" WSAECONNRESET olarak gelir): eşleştirme ekranı açık değil.
        null when Any(errors, "search response") && Any(errors, "Connection refused", "WSA error 10054") => RegistrationFailure.PairingClosed,
        // PS5 aramaya yanıt verdi, bağlantı açılamadı: "PS5 yanıt vermedi" değildir (GitHub #590).
        null when Any(errors, "connect for request") => RegistrationFailure.ConnectFailed,
        // Eskiden yalnız "search response" ve "connect for search" sayılıyordu; aramanın gönderilemediği
        // ("failed to send search") durumlar genel "kodu kabul etmedi"ye düşüyordu.
        null when Any(errors, "search response", "connect for search", "send search", "Regist search failed",
                      "Regist connect failed") => RegistrationFailure.NoAnswer,
        null when Any(errors, "response HTTP header", "receiving response content", "receive response content") => RegistrationFailure.NoReply,
        _ => RegistrationFailure.Failed,
    };

    /// <summary>Boş port ya da soket kalmadığını söyleyen hata metinleri: 10049 WSAEADDRNOTAVAIL, 10055 WSAENOBUFS,
    /// 10024 WSAEMFILE (Mac ve Android'de strerror metinleri).</summary>
    private static readonly string[] NoFreePortErrors =
        ["assign requested address", "No buffer space", "Too many open files", "WSA error 10049", "WSA error 10055", "WSA error 10024"];

    /// <summary>Bu hatadan sonra aynı kodla yeniden denensin mi. Yalnız arama yanıtsız kaldıysa: PS5 aramaya bir kez yanıt
    /// verdikten sonra yeni aramayı reddeder; eskiden yapılan iki deneme daha hep reddediliyor ve kullanıcı asıl hata
    /// yerine "Connection refused"u görüp PS5'in bağlanmayı reddettiğini sanıyordu (GitHub #590).</summary>
    internal static bool ShouldRetry(RegistrationFailure failure, int attempt) =>
        failure == RegistrationFailure.NoAnswer && attempt < SearchAttempts;

    /// <summary>Kaçıncı denemede aramanın hangi yoldan gideceği. PS5: hep <see cref="RegistSearch.Direct"/> (değişmedi).
    /// PS4: önce doğrudan, yanıt yoksa bağlanmamış soketten, o da yanıtsızsa yayınla (IPv6 adreste yayın yok). İlk gerçek
    /// PS4 denemesinde (#1576, Windows beta.117) PS4 aramada bulundu ama doğrudan kayıt aramasına üç kez yanıt vermedi.</summary>
    internal static RegistSearch SearchMode(ConsoleKind kind, int attempt, string host) =>
        kind == ConsoleKind.PS5 || attempt <= 1 ? RegistSearch.Direct
        : attempt == 2 || host.Contains(':') ? RegistSearch.Open
        : RegistSearch.Broadcast;

    /// <summary>Aramanın gönderileceği adres: yayında 255.255.255.255, yoksa konsolun adresi.</summary>
    internal static string SearchHost(string host, RegistSearch mode) => mode == RegistSearch.Broadcast ? BroadcastHost : host;

    /// <summary>Konsol aramaya yanıt verdikten sonra mı düştü (kod, hesap, bağlantı ya da yanıt hatası).</summary>
    internal static bool ConsoleAnswered(RegistrationFailure failure) => failure is RegistrationFailure.WrongAccount
        or RegistrationFailure.WrongCode or RegistrationFailure.InUse or RegistrationFailure.VersionMismatch
        or RegistrationFailure.ConsoleCrashed or RegistrationFailure.PairingClosed or RegistrationFailure.ConnectFailed
        or RegistrationFailure.NoReply;

    /// <summary>Önceki denemenin hatası mı gösterilsin: yedek yol (bağlanmamış soket, yayın) konsola hiç ulaşmadan düştüyse
    /// (ör. yayın bu ağda gönderilemedi) asıl hata önceki denemenin "yanıt vermedi"sidir.</summary>
    internal static bool KeepPrevious(RegistrationFailure previous, RegistrationFailure current, RegistSearch mode) =>
        mode != RegistSearch.Direct && previous == RegistrationFailure.NoAnswer && !ConsoleAnswered(current);

    /// <summary>Yedek yolla yapılan denemenin günlük satırı.</summary>
    internal static string SearchNote(ConsoleKind kind, RegistSearch mode, int attempt) => mode switch
    {
        RegistSearch.Open => $"{kind.Name()} kayıt araması bağlanmamış soketle (deneme {attempt})",
        RegistSearch.Broadcast => $"{kind.Name()} kayıt araması ağa yayınla, {BroadcastHost} (deneme {attempt})",
        _ => $"{kind.Name()} kayıt araması doğrudan (deneme {attempt})",
    };

    private static bool Any(IReadOnlyList<string>? errors, params string[] needles) =>
        errors?.Any(line => needles.Any(needle => line.Contains(needle, StringComparison.Ordinal))) == true;

    /// <summary>Hata iletisine eklenen ayrıntı: PS5'in kodu, o yoksa libchiaki'nin ilk (en belirleyici) hata satırı.</summary>
    internal static string? DetailFrom(IReadOnlyList<string> errors)
    {
        var reported = errors.FirstOrDefault(line => line.Contains(ReasonPrefix, StringComparison.Ordinal));
        if (reported is not null) return reported[(reported.IndexOf(ReasonPrefix, StringComparison.Ordinal) + ReasonPrefix.Length)..];
        return errors.Count > 0 ? errors[0] : null;
    }

    /// <summary>Adresteki konsolun hedefi: adres PS5 ve PS4 aramasıyla bir kez sorulur; yanıt yoksa null (tür bilinmiyor).</summary>
    internal static int? ProbeTarget(string host) =>
        ConsoleDiscovery.Discover(host, TimeSpan.FromMilliseconds(1500), ConsoleTarget.All).FirstOrDefault()?.Target;

    /// <summary>Kayıt aramasının adımları. Hedef biliniyorsa o türün yolları (<see cref="SearchMode"/>: PS5 hep doğrudan; PS4
    /// doğrudan, bağlanmamış soket, yayın). Bilinmiyorsa (elle yazılan adres yoklamaya yanıt vermedi, kullanıcı "Otomatik"
    /// bıraktı) iki tür sırayla: PS5 doğrudan, PS4 doğrudan, PS5 doğrudan, PS4 bağlanmamış soket, PS5 doğrudan, PS4 yayın (#1672).</summary>
    internal static IReadOnlyList<SearchStep> SearchSteps(int? target, string host)
    {
        if (target is { } known)
            return [.. Enumerable.Range(1, SearchAttempts).Select(attempt => new SearchStep(known, SearchMode(ConsoleTarget.KindOf(known), attempt, host)))];
        return [.. SearchSteps(ConsoleTarget.Ps5V1, host).Zip(SearchSteps(ConsoleTarget.Ps4V10, host)).SelectMany(pair => new[] { pair.First, pair.Second })];
    }

    /// <summary>Bu adımdan sonra plan sürsün mü: arama yanıtsız kaldıysa ya da yedek yol (bağlanmamış soket, yayın) konsola
    /// ulaşmadan düştüyse sıradaki adım denenir. Konsol yanıt verdiyse (kod, hesap, bağlantı) durulur.</summary>
    internal static bool Continues(RegistrationFailure failure, RegistSearch mode, bool last) =>
        !last && (failure == RegistrationFailure.NoAnswer || (mode != RegistSearch.Direct && !ConsoleAnswered(failure)));

    /// <summary>Hatanın konsol türü: hedef biliniyorsa onun türü; bilinmiyorsa yalnız konsol bu türün aramasına gerçekten
    /// yanıt verdiyse o adımın türü. "Connection refused" (<see cref="RegistrationFailure.PairingClosed"/>) türü göstermez: null.</summary>
    internal static ConsoleKind? FailureKind(int? target, SearchStep step, RegistrationFailure failure) =>
        target is { } known ? ConsoleTarget.KindOf(known)
        : ConsoleAnswered(failure) && failure != RegistrationFailure.PairingClosed ? step.Kind
        : null;

    /// <summary>Planın günlük satırı: tür bilinmiyorken her adım, biliniyorken yalnız yedek yollar yazılır.</summary>
    internal static string? StepNote(int? target, SearchStep step, int attempt) =>
        target is null || step.Mode != RegistSearch.Direct ? SearchNote(step.Kind, step.Mode, attempt) : null;

    private static string ModeName(RegistSearch mode) => mode switch
    {
        RegistSearch.Open => "bağlanmamış soket",
        RegistSearch.Broadcast => "yayın",
        _ => "doğrudan",
    };

    /// <summary>Planı yürütür: <paramref name="once"/> tek bir aramayı ve kaydı dener (yerel kütüphane; testte sahte konsol),
    /// başarısızsa <see cref="RegistrationException"/> atar. Dönen kayıt yanıt veren türün hedefini taşır.</summary>
    internal static RegisteredConsole RunSteps(string host, int? target, Func<SearchStep, RegisteredConsole> once,
                                               Action<string>? log = null, Action? pause = null)
    {
        log ??= _ => { };
        var steps = SearchSteps(target, host);
        if (target is null) log($"Konsol türü bilinmiyor ({host} yoklamaya yanıt vermedi): kayıt araması PS5 ve PS4 yollarıyla denenecek");
        RegistrationException? previous = null;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            if (StepNote(target, step, index + 1) is { } note) log(note);
            RegistrationException error;
            try
            {
                return once(step);
            }
            catch (RegistrationException caught)
            {
                error = caught;
            }
            var kind = FailureKind(target, step, error.Failure);
            var failure = new RegistrationException(error.Failure, error.Reason, error.Detail, kind);
            log($"{kind?.Name() ?? "Konsol"} kaydı başarısız ({host}, {step.Kind.Name()} {ModeName(step.Mode)}, deneme {index + 1}): {error.Failure} {error.Detail}".TrimEnd());
            if (!Continues(error.Failure, step.Mode, index == steps.Count - 1))
            {
                if (previous is not null && KeepPrevious(previous.Failure, error.Failure, step.Mode)) throw previous;
                throw failure;
            }
            if (error.Failure == RegistrationFailure.NoAnswer) previous = failure;
            pause?.Invoke();
        }
        throw previous ?? new RegistrationException(RegistrationFailure.Failed, console: target is { } t ? ConsoleTarget.KindOf(t) : null);
    }

    private static RegisteredConsole Register(string host, byte[] accountId, uint pin, int? target, bool chosen)
    {
        NativeMethods.EnsureInitialized();
        var kind = target is { } known ? ConsoleTarget.KindOf(known).Name() : "Konsol";
        RemotePlayLog.Note($"{kind} kaydı başlıyor: {host}, hesap kimliği {Convert.ToBase64String(accountId)}"
                           + (target is null ? " (tür bilinmiyor)" : kind == "PS5" ? "" : $" (hedef {target})")
                           + (target is not null && !chosen ? " (tür yoklamayla bulundu)" : ""));
        return RunSteps(host, target, step => RegisterOnce(host, accountId, pin, step), RemotePlayLog.Note, () => Thread.Sleep(500));
    }

    /// <summary>Tek arama ve kayıt denemesi (libchiaki). Başarısızsa <see cref="RegistrationException"/>.</summary>
    private static unsafe RegisteredConsole RegisterOnce(string host, byte[] accountId, uint pin, SearchStep step)
    {
        var target = step.Target;
        var mode = step.Mode;
        var kind = step.Kind.Name();
        {
            var errors = new List<string>();
            var handle = GCHandle.Alloc(errors);
            NativeMethods.RegisteredConsoleNative output;
            uint reason;
            int result;
            try
            {
                delegate* unmanaged[Cdecl]<int, byte*, nint, void> log = &OnLog;
                fixed (byte* account = accountId)
                    result = NativeMethods.cs_register_search(SearchHost(host, mode), account, pin, target,
                                                              mode == RegistSearch.Direct ? 0 : 1, &output, &reason, (nint)log,
                                                              GCHandle.ToIntPtr(handle));
            }
            finally
            {
                handle.Free();
            }

            if (result == 0)
            {
                var registered = new RegisteredConsole(host, NativeMethods.FixedString(output.Nickname, 0x20),
                                                       new ReadOnlySpan<byte>(output.RegistKey, 0x10).ToArray(),
                                                       new ReadOnlySpan<byte>(output.Morning, 0x10).ToArray(),
                                                       ConsoleIdentity.FromMac(new ReadOnlySpan<byte>(output.ServerMac, 6)), target);
                RemotePlayLog.Note($"{kind} kaydı tamam ({host}): {registered.Name}");
                return registered;
            }

            IReadOnlyList<string> lines;
            lock (errors) lines = [.. errors];
            uint? reported = result == 1 && reason != 0 ? reason : null;
            // 2: libchiaki iptali yalnız cs_register'ın 30 sn'lik süresi dolunca durdurmasıyla olur; PS5 yanıt vermemiştir.
            var failure = result switch
            {
                1 => FailureFrom(reported, lines),
                2 => RegistrationFailure.NoReply,
                _ => RegistrationFailure.Failed,
            };
            var detail = DetailFrom(lines) ?? result switch
            {
                1 => null,
                2 => "no answer within 30 s",
                _ => $"native error {result}",
            };
            throw new RegistrationException(failure, reported, detail, step.Kind);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnLog(int level, byte* message, nint user)
    {
        try
        {
            var text = NativeMethods.Utf8(message);
            RemotePlayLog.Write(level, text);
            if (level == 0 && text is not null && GCHandle.FromIntPtr(user).Target is List<string> errors)
                lock (errors) errors.Add(text);
        }
        catch
        {
            // Yerel iş parçacığına istisna sızmamalı.
        }
    }
}

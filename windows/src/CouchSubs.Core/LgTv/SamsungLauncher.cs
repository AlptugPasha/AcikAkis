// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core.LgTv;

/// <summary>sdb <c>0 was_execute</c> yanıtının anlamı (TvInstall SamsungAppLaunch; Mac/iPhone SamsungSdbOpen, Android SdbOpen).</summary>
public enum SamsungSdbOpen
{
    /// <summary>Açılamadı: geliştirici modu kapalı, Host PC IP başka cihaz, TV "launch failed" dedi ya da yanıt anlaşılmadı.</summary>
    Failed,
    /// <summary>Uygulama kapalıydı, yeni açıldı ("app_id[…] launched").</summary>
    Launched,
    /// <summary>Uygulama zaten çalışıyordu, yalnız öne geldi ("app_id[…] resumed"); sayfa yeniden yüklenmez.</summary>
    Resumed,
}

/// <summary>
/// Bekçinin Samsung'da TV uygulamasını açma yolu: önce geliştirici bağlantısı (sdb, <c>was_execute</c>), olmazsa uzaktan
/// kumanda bağlantısı (8002, ilk bağlantıda TV izin sorar). Samsung önplandaki uygulamayı söylemez; bekçi yalnız açar.
/// <para>
/// #1248 (beta.95, Samsung 2020): bilgisayar altyazı akışını "alındı gelmedi" diye kapattıktan sonra TV uygulaması hâlâ
/// çalışıyordu; <c>was_execute</c> her seferinde "resumed" diyordu (uygulama yalnız öne geliyor, sayfa yeniden yüklenmiyor
/// ve akışa bağlanmıyordu). "resumed" başarısız sayıldığı için bekçi 8002 yoluna düşüyor, TV "Samsung sunucusuna
/// bağlanılamıyor (AS400)" diyordu; düzelmesi için TV'yi fişten çekmek gerekiyordu. Artık "resumed" uygulamanın çalıştığı
/// sayılır, 8002'ye geçilmez: sayfaya kendisi yeniden bağlanması için <see cref="ResumeWait"/> kadar süre tanınır (TV
/// uygulaması 0.9.104'ten beri öne gelince akışı yeniden kurar), bağlanmazsa uygulama sdb ile kapatılıp yeniden açılır
/// (sayfa temiz yüklenir). Mac, iPhone ve Android ile aynı.
/// </para>
/// <para>
/// TV'nin adresi değişince (modem TV'ye yeni adres verdi; Samsung 55QN70F, 30 Kas): sdb kayıtlı eski adrese gidip
/// açamıyor, uzaktan kumanda yolu (<c>connectRemote</c>, TV'yi ağda yeniden bulur) TV'yi yeni adreste bulup açma komutunu
/// 8002'den gönderiyordu; Tizen 9.0 bu komutu sessizce yok sayıyor (#412), uygulama açılmıyordu. Bekçi de sdb'yi çeviri
/// bitene kadar eski adrese yöneltiyordu: kullanıcı TV'yi elle yeniden eklemek zorunda kalıyordu. Artık
/// <c>connectRemote</c> TV'yi yeni adreste bulduysa (<c>currentHost</c> değişti) 8002'den önce sdb yeni adreste bir kez
/// daha denenir.
/// </para>
/// </summary>
/// <param name="openWithSdb">sdb ile açar; argüman true ise önce kapatır (<c>was_kill</c>).</param>
/// <param name="appConnected">TV uygulaması bilgisayara bağlı mı (altyazı akışı açık).</param>
/// <param name="currentHost">TV'nin şu an bilinen adresi (bekçinin yeniden bulucusundaki kayıt); sdb de bu adrese gitmeli.</param>
public sealed class SamsungLauncher(Func<bool, Task<SamsungSdbOpen>> openWithSdb, Func<bool> appConnected,
                                    Func<Task<ITvControl>> connectRemote, TimeSpan? resumeWait = null, TimeSpan? poll = null,
                                    Action<string>? log = null, Func<string>? currentHost = null) : ITvControl
{
    /// <summary>"resumed"dan sonra TV uygulamasının kendiliğinden bağlanması için beklenen süre.</summary>
    public static readonly TimeSpan ResumeWait = TimeSpan.FromSeconds(10);

    private readonly TimeSpan wait = resumeWait ?? ResumeWait;
    private readonly TimeSpan every = poll ?? TimeSpan.FromMilliseconds(500);
    private readonly Action<string> write = log ?? SubtitleLog.Write;
    private readonly Func<string> host = currentHost ?? (() => "");

    public async Task LaunchAsync(string appId, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        var before = host();
        if (await OpenWithDeveloperConnectionAsync(cancellationToken)) return;
        using var remote = await connectRemote();
        var now = host();
        if (now != before)
        {
            write($"Samsung: TV yeni adreste bulundu ({before} → {now}); geliştirici bağlantısı (sdb) yeni adreste deneniyor");
            if (await OpenWithDeveloperConnectionAsync(cancellationToken)) return;
        }
        await remote.LaunchAsync(appId, parameters, cancellationToken);
    }

    /// <summary>sdb ile açar. Açıldıysa ya da uygulama zaten çalışıyorsa ("resumed") true: uzaktan kumanda yolu denenmez.</summary>
    private async Task<bool> OpenWithDeveloperConnectionAsync(CancellationToken cancellationToken)
    {
        switch (await openWithSdb(false))
        {
            case SamsungSdbOpen.Launched:
                return true;
            case SamsungSdbOpen.Resumed:
                if (await WaitForConnectionAsync(cancellationToken)) return true;
                write($"Samsung: TV uygulaması çalışıyordu (resumed) ama {wait.TotalSeconds:0} sn'de bağlanmadı; kapatılıp yeniden açılıyor");
                var restarted = await openWithSdb(true);
                if (restarted != SamsungSdbOpen.Launched)
                    write($"Samsung: TV uygulaması kapatılıp açılamadı ({restarted.ToString().ToLowerInvariant()}); uzaktan kumanda yolu denenmiyor, bekçi yeniden dener");
                return true;
            default:
                return false;
        }
    }

    /// <summary>TV uygulaması <see cref="ResumeWait"/> içinde bağlandıysa true.</summary>
    private async Task<bool> WaitForConnectionAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < deadline)
        {
            if (appConnected()) return true;
            await Task.Delay(every, cancellationToken);
        }
        return appConnected();
    }

    public Task<string> ForegroundAppIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("");

    public void Dispose() { }
}

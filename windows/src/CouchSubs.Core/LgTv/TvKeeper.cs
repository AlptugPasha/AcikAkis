// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core.LgTv;

/// <summary>
/// TV uygulamasını açık tutar: TV kendi HDMI ya da yayın girişine geçerse (SimpLink/CEC) uygulamayı
/// yeniden öne getirir. TV kapalıysa ya da bağlantı koparsa bir sonraki kontrolde yeniden bağlanır.
/// <para>
/// Kullanıcı TV'de bilerek başka girişe geçiyorsa zorlanmaz: uygulama <see cref="StandDownAfter"/> kez
/// <see cref="StandDownWindow"/> içinde girişten geri getirildiyse ve TV yine girişteyse bekçi çekilir ("PS kapalıyken HDMI
/// değiştirince TV sürekli CouchSubs'a geri atıyor"). Kullanıcı CouchSubs'ı TV'de kendisi açınca, bağlantı yenilenince
/// ya da çeviri yeniden başlayınca bekçi işine döner. SimpLink/CEC'in bir iki kez girişe geçirmesi sınırın altında kalır.
/// </para>
/// <para>
/// PS tuşu (HDMI-CEC "One Touch Play") TV'yi konsolun kendi HDMI girişine geçirir; oyunda PS menüsü her açıldığında olur.
/// TV uygulaması gösterdiği girişi bildirdiyse (<paramref name="consolePort"/>) o girişe geçiş kullanıcı ısrarı sayılmaz,
/// uygulama her seferinde geri getirilir; yalnız bir dakikada <see cref="ConsoleLoopLimit"/> kez olursa (bitmeyen CEC
/// döngüsü) bekçi çekilir. Başka HDMI numarası ve yayın eskisi gibi sayılır, başka uygulamalara (Netflix) dokunulmaz.
/// LG'de önplan <see cref="ForegroundPoll"/>'da bir sorulur: eskiden 5 sn'de bir soruluyordu, PS tuşundan sonra çeviri
/// 5-6 sn ekrandan gidiyordu ve kısa sürede dört PS basışı bekçiyi çekiyordu (X, Kas 2026).
/// </para>
/// </summary>
/// <param name="appConnected">
/// Verilirse (Samsung) TV'ye yalnız TV uygulaması bilgisayara bağlı değilken dokunulur: uygulama açılır, bağlantı hemen
/// kapatılır. Samsung önplandaki uygulamayı söylemediği için sürekli açık "uzaktan kumanda" bağlantısı gereksizdi; yeniden
/// kurulan bağlantı TV'de bildirim çıkarıp PS5 kolunu düşürüyordu (#5). Denemeler <paramref name="relaunchInterval"/>'dan
/// başlayıp seyrelir ve sınırlıdır (bkz. <see cref="SamsungOpenRule"/>).
/// </param>
/// <param name="consolePort">TV uygulamasının gösterdiği HDMI girişi (1-4; altyazı akışına bağlanırken bildirir), bilinmiyorsa null.</param>
/// <param name="onOpenResult">Her açma denemesinin sonucu: açıldıysa null, TV'ye ulaşılamadıysa ya da açamadıysa
/// <see cref="TvOpenProblem.Unreachable"/> (ana ekrandaki satır).</param>
/// <param name="tvConnected">LG: TV uygulaması bilgisayara bağlı mı (altyazı akışı açık). Verilirse açık ve bağlı uygulamaya
/// yeni kurulan bağlantıda açma komutu gitmez (bkz. <see cref="ReopenBackoff"/>).</param>
public sealed class TvKeeper(Func<Task<ITvControl>> connect, string appId, IReadOnlyDictionary<string, string> parameters,
                             Func<bool>? appConnected = null, TimeSpan? relaunchInterval = null, Func<DateTime>? clock = null,
                             Func<int?>? consolePort = null, Action<TvOpenProblem?>? onOpenResult = null,
                             Func<bool>? tvConnected = null) : IDisposable
{
    /// <summary>
    /// LG'de yeniden kurulan SSAP bağlantısında (TV kapanıp açıldı, bağlantı koptu, alındı kesildi) iki açma arasındaki en
    /// kısa süre: ilk yeniden açma hemen, sonra 30 sn, 1, 2, 5 dk. #1055 (beta.86, LG OLED C4): bekçi her yeni bağlantıda,
    /// uygulama açık ve bağlıyken de <c>system.launcher/launch</c> gönderiyordu; webOS uygulamayı yeniden başlatıp HDMI
    /// görüntüsünü yeniden kuruyor, ekran kararıp "HDR" yazısıyla geri geliyordu. Alındı denetimi her kopuşta bekçiyi
    /// yenilediği için bu, çeviri başlarken 6-7 kez ve sonra aralıklı oldu. Mac/iPhone ve Android ile aynı.
    /// </summary>
    public static readonly TimeSpan[] ReopenBackoff =
        [TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(300)];
    /// <summary>Uygulama bu kadar kesintisiz bağlı kalınca geri çekilme sıfırlanır.</summary>
    public static readonly TimeSpan HealthyReset = TimeSpan.FromMinutes(10);
    private bool opened;
    /// <summary>LG: uygulama kurulumdan sonra kapatıldı (<see cref="ReopenApp"/>); yeni bağlantıda bağlı görünse de açılır.</summary>
    private bool launchAfterClose;
    private int reopens;
    private DateTime? lastReopen;
    private DateTime? connectedSince;

    /// <summary>Bu kadar zorla geri getirmeden sonra TV yine girişteyse bekçi çekilir.</summary>
    public const int StandDownAfter = 3;
    public static readonly TimeSpan StandDownWindow = TimeSpan.FromSeconds(90);
    /// <summary>LG'de önplandaki uygulamanın sorulma aralığı (açık SSAP bağlantısında tek istek; TV'de bir şey göstermez).</summary>
    public static readonly TimeSpan ForegroundPoll = TimeSpan.FromSeconds(1);
    /// <summary>Geri getirdikten sonra bu kadar beklenir: TV uygulamayı öne alırken önplan bir an eski girişi gösterir.</summary>
    public static readonly TimeSpan LaunchSettle = TimeSpan.FromSeconds(2);
    /// <summary>Konsol girişinden bir dakikada bu kadar geri getirmeden sonra bekçi çekilir (bitmeyen CEC döngüsü).</summary>
    public const int ConsoleLoopLimit = 10;
    public static readonly TimeSpan ConsoleLoopWindow = TimeSpan.FromSeconds(60);

    private readonly Func<DateTime> now = clock ?? (() => DateTime.UtcNow);
    /// <summary>Uygulamanın girişten geri getirildiği anlar (pencere içindekiler).</summary>
    private readonly List<DateTime> forced = [];
    /// <summary>Uygulamanın konsol girişinden (PS tuşu) geri getirildiği anlar.</summary>
    private readonly List<DateTime> consoleReturns = [];
    private DateTime? lastForced;
    private bool stoodDown;

    /// <summary>Kullanıcı girişte kalmakta ısrar etti; bekçi uygulamayı öne getirmiyor.</summary>
    public bool StoodDown => stoodDown;

    private readonly SemaphoreSlim tickLock = new(1, 1);
    private ITvControl? control;
    private CancellationTokenSource? loop;

    /// <summary>Kullanıcının bilerek açtığı uygulamalara (Netflix vb.) dokunulmaz; yalnız giriş ve yayın ekranları.</summary>
    public static bool IsInputOrLiveTv(string appId) =>
        appId.StartsWith("com.webos.app.hdmi", StringComparison.Ordinal)
        || appId.StartsWith("com.webos.app.externalinput", StringComparison.Ordinal)
        || appId == "com.webos.app.livetv";

    /// <summary>Önplandaki uygulama, TV uygulamasının gösterdiği HDMI girişi mi (LG: <c>com.webos.app.hdmi2</c>).</summary>
    public static bool IsConsoleInput(string appId, int? port) =>
        port is >= 1 and <= 4 && appId == "com.webos.app.hdmi" + port;

    /// <summary>
    /// TV'nin geçtiği HDMI girişi, TV uygulamasının gösterdiğinden başkaysa numarası (yoksa null). Uygulama bununla
    /// yeniden açılır (<c>seenInput</c>): kayıtlı giriş yanlışsa (konsol başka girişte, #1598) TV uygulaması doğru girişe
    /// geçer.
    /// </summary>
    public static int? SeenInput(string appId, int? port)
    {
        const string prefix = "com.webos.app.hdmi";
        if (!appId.StartsWith(prefix, StringComparison.Ordinal)) return null;
        if (!int.TryParse(appId.AsSpan(prefix.Length), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number)) return null;
        return number is >= 1 and <= 4 && number != port ? number : null;
    }

    private static IReadOnlyDictionary<string, string> WithSeenInput(IReadOnlyDictionary<string, string> parameters, int? seen)
    {
        if (seen is not { } input) return parameters;
        var copy = new Dictionary<string, string>(parameters) { ["seenInput"] = input.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        return copy;
    }

    /// <summary>Bir kontrol. Hata fırlatmaz; bağlantı sorununda bir sonraki kontrolde yeniden dener.</summary>
    public async Task TickAsync()
    {
        await tickLock.WaitAsync();
        var opening = control is null;
        try
        {
            if (appConnected is not null)
            {
                await LaunchIfAppIsAwayAsync(appConnected());
                return;
            }
            if (control is null)
            {
                var fresh = await connect();
                control = fresh;
                if (tvConnected is not null)
                {
                    await OpenOnFreshConnectionAsync(fresh);
                    return;
                }
                await fresh.LaunchAsync(appId, parameters);
                onOpenResult?.Invoke(null);
                return;
            }
            var time = now();
            NoteHealth(time);
            if (lastForced is { } last && time - last < LaunchSettle) return;
            var current = await control.ForegroundAppIdAsync();
            if (current == appId)
            {
                // Uygulama önde. Bekçi çekilmişken öndeyse kullanıcı onu kendisi açmıştır: bekçi işine döner.
                if (stoodDown) { stoodDown = false; forced.Clear(); consoleReturns.Clear(); }
                return;
            }
            if (!IsInputOrLiveTv(current) || stoodDown) return;
            if (IsConsoleInput(current, consolePort?.Invoke()))
            {
                // PS tuşu: konsol TV'yi kendi girişine geçirdi. Kullanıcı ısrarı sayılmaz, hemen geri getirilir.
                consoleReturns.RemoveAll(at => time - at > ConsoleLoopWindow);
                if (consoleReturns.Count >= ConsoleLoopLimit)
                {
                    stoodDown = true;
                    return;
                }
                consoleReturns.Add(time);
                lastForced = time;
                await control.LaunchAsync(appId, parameters);
                return;
            }
            forced.RemoveAll(at => time - at > StandDownWindow);
            if (forced.Count >= StandDownAfter)
            {
                stoodDown = true;
                return;
            }
            forced.Add(time);
            lastForced = time;
            await control.LaunchAsync(appId, WithSeenInput(parameters, SeenInput(current, consolePort?.Invoke())));
        }
        catch
        {
            // Bağlanıp açma denemesi olmadıysa (TV kapalı, başka ağda, açmayı reddetti) bildirilir; açık bağlantının
            // kopması bir sonraki denemede bildirilir.
            if (opening) onOpenResult?.Invoke(TvOpenProblem.Unreachable);
            control?.Dispose();
            control = null;
        }
        finally
        {
            tickLock.Release();
        }
    }

    /// <summary>
    /// LG, yeni kurulan SSAP bağlantısı (<c>tvConnected</c> verildiyse). Açık ve bağlı uygulamaya açma komutu gitmez: webOS
    /// önde çalışan uygulamayı da yeniden başlatıyor, HDMI görüntüsü yeniden kuruluyordu (#1055). İlk açılışta uygulama
    /// bağlı değilse eskisi gibi bir kez açılır (adres ve anahtar parametreyle gider). Sonraki bağlantılarda uygulama bağlı
    /// değilse (kapandı, arka plana düştü ya da önde ama yanıtsız) <see cref="ReopenBackoff"/> aralığıyla açılır; aralık
    /// dolmadıysa bir sonraki kontrol önplana bakar (PS tuşundan dönüş eskisi gibi).
    /// </summary>
    private async Task OpenOnFreshConnectionAsync(ITvControl fresh)
    {
        var time = now();
        NoteHealth(time);
        if (launchAfterClose)
        {
            // Kurulumdan sonra uygulama kapatıldı: sunucu kopan akışı henüz fark etmemiş olabilir, bağlı sayılmaz.
            launchAfterClose = false;
            await fresh.LaunchAsync(appId, parameters);
            opened = true;
            onOpenResult?.Invoke(null);
            return;
        }
        if (tvConnected?.Invoke() == true)
        {
            opened = true;
            onOpenResult?.Invoke(null);
            return;
        }
        if (!opened)
        {
            await fresh.LaunchAsync(appId, parameters);
            opened = true;
            onOpenResult?.Invoke(null);
            return;
        }
        if (lastReopen is { } last && reopens > 0 && time - last < ReopenBackoff[Math.Min(reopens - 1, ReopenBackoff.Length - 1)])
        {
            onOpenResult?.Invoke(null);
            return;
        }
        reopens++;
        lastReopen = time;
        lastForced = time;
        await fresh.LaunchAsync(appId, parameters);
        onOpenResult?.Invoke(null);
    }

    /// <summary>Uygulama <see cref="HealthyReset"/> boyunca kesintisiz bağlı kaldıysa yeniden açmanın geri çekilmesi sıfırlanır.</summary>
    private void NoteHealth(DateTime time)
    {
        if (tvConnected is null) return;
        if (!tvConnected())
        {
            connectedSince = null;
            return;
        }
        connectedSince ??= time;
        if (time - connectedSince >= HealthyReset)
        {
            reopens = 0;
            lastReopen = null;
        }
    }

    /// <summary>
    /// Samsung'da açma komutu gittikten sonra TV uygulamasının bağlanması için beklenen süre; bağlanmazsa ana ekranda "TV
    /// açmadı" yazar. Samsung <c>ed.apps.launch</c>'ın açılışı söyleyen bir yanıtını vermez: bazı TV'ler (Tizen 9.0, #412;
    /// iPhone'da Samsung, 21 Kas) komutu alıp uygulamayı açmıyor, neden satırı boş kalıyordu (Mac/iPhone ile aynı).
    /// </summary>
    public static readonly TimeSpan SamsungOpenCheck = TimeSpan.FromSeconds(15);

    /// <summary>Samsung: son açma komutunun gittiği an (uygulama bağlanınca ya da "TV açmadı" bildirilince sıfırlanır).</summary>
    private DateTime? sentAt;
    private TvOpenProblem? lastReported;

    /// <summary>Samsung: ne zaman açılacağı (seyrelen aralık ve üst sınır; <see cref="Reconnect"/> sıfırlar).</summary>
    private readonly SamsungOpenRule samsungRule = new(interval: relaunchInterval);
    /// <summary>Samsung: sınır dolunca günlüğe bir kez yazılır.</summary>
    private bool exhaustedLogged;

    private async Task LaunchIfAppIsAwayAsync(bool connected)
    {
        var time = now();
        var tryNow = samsungRule.ShouldTry(connected, time);
        if (connected)
        {
            sentAt = null;
            return;
        }
        if (sentAt is { } sent && time - sent >= SamsungOpenCheck)
        {
            sentAt = null;
            Report(TvOpenProblem.NotOpened);
        }
        if (!tryNow)
        {
            if (samsungRule.Exhausted && !exhaustedLogged)
            {
                exhaustedLogged = true;
                SubtitleLog.Write($"TV uygulamasını açma ({appId}): {samsungRule.MaxAttempts} denemede bağlanmadı, otomatik açma durdu (\"TV'de aç\" ya da çeviriyi yeniden başlatmak yeniden dener)");
            }
            return;
        }
        var attempt = $"{samsungRule.Attempts}/{samsungRule.MaxAttempts}";
        try
        {
            using var fresh = await connect();
            await fresh.LaunchAsync(appId, parameters);
            sentAt = now();
            SubtitleLog.Write($"TV uygulamasını açma denemesi {attempt} ({appId}): açma komutu gitti");
            // TV bir önceki komutta da açmadıysa neden satırı yeniden gönderilen komutla silinmez (her 30 sn'de yanıp sönmesin).
            if (lastReported == TvOpenProblem.NotOpened) return;
            Report(null);
        }
        catch (SsapException error) when (error.Reason == SamsungClient.NotInstalledReason)
        {
            // Samsung: TV kurulu olduğunu doğrulamadı, açma komutu gönderilmedi (kurulum gerekiyor; TV yanıt verdi).
            SubtitleLog.Write($"TV uygulamasını açma denemesi {attempt} ({appId}): kurulu değil");
            Report(TvOpenProblem.NotInstalled);
        }
        catch (Exception error)
        {
            // TV kapalı ya da ulaşılamıyor; bir sonraki denemede yeniden.
            SubtitleLog.Write($"TV uygulamasını açma denemesi {attempt} ({appId}): TV'ye ulaşılamadı ({error.GetType().Name})");
            Report(TvOpenProblem.Unreachable);
        }
    }

    private void Report(TvOpenProblem? problem)
    {
        lastReported = problem;
        onOpenResult?.Invoke(problem);
    }

    /// <summary>
    /// <paramref name="interval"/>: kontrol aralığı. LG'de (önplan sorulan bekçi) en çok <see cref="ForegroundPoll"/>;
    /// Samsung'da verilen aralık kullanılır (TV'ye yine en çok <c>relaunchInterval</c>'da bir dokunulur).
    /// </summary>
    public void Start(TimeSpan? interval = null)
    {
        loop?.Cancel();
        var cancellation = new CancellationTokenSource();
        loop = cancellation;
        var delay = PollInterval(interval ?? TimeSpan.FromSeconds(5));
        _ = Task.Run(async () =>
        {
            while (!cancellation.IsCancellationRequested)
            {
                await TickAsync();
                try { await Task.Delay(delay, cancellation.Token); } catch (OperationCanceledException) { }
            }
        });
    }

    /// <summary>Kontrol aralığı: LG'de PS tuşundan sonra en geç ~2 sn'de geri gelinsin diye en çok <see cref="ForegroundPoll"/>.</summary>
    public TimeSpan PollInterval(TimeSpan requested) =>
        appConnected is null && requested > ForegroundPoll ? ForegroundPoll : requested;

    /// <summary>Bilgisayar uykudan uyandığında: bağlantıyı yenile.</summary>
    public void Reconnect()
    {
        control?.Dispose();
        control = null;
        samsungRule.Reset();
        exhaustedLogged = false;
        sentAt = null;
        lastReported = null;
        stoodDown = false;
        forced.Clear();
        consoleReturns.Clear();
        lastForced = null;
    }

    /// <summary>
    /// LG: TV uygulaması kurulumdan sonra (ya da eski sürümde çalıştığı için) kapatıldı; bağlantı yeniden kurulur ve uygulama
    /// bağlı görünse de bir kez açılır (adres ve anahtar parametreyle). Mac TVKeeper.reopenApp ile aynı.
    /// </summary>
    public void ReopenApp()
    {
        Reconnect();
        launchAfterClose = true;
    }

    public void Stop()
    {
        loop?.Cancel();
        loop = null;
        control?.Dispose();
        control = null;
    }

    public void Dispose() => Stop();
}

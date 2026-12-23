// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CouchSubs.RemotePlay;

/// <summary>AçıkAkış: akış kodlayıcısı (chiaki-ng'deki gibi).</summary>
public enum PlayCodec { H264, H265 }

/// <summary>AçıkAkış: görüntü büyütme. <c>Auto</c>: NVIDIA RTX / Intel Video Super Resolution varsa o, yoksa Lanczos.</summary>
public enum PlayUpscale { Off, Auto, Vsr, Lanczos }

/// <summary>
/// AçıkAkış: oyunu bu bilgisayarda oynama ayarları (chiaki-ng'nin yayın ayarları). PS5 bağlantısı açıkken görüntü oyun
/// penceresinde (D3D11) gösterilir, ses çalınır, kol PS5'e gider; altyazı okuması aynı görüntüden yapılır, ikinci bağlantı yoktur.
/// </summary>
public sealed record PlaySettings
{
    /// <summary>Kapalıysa eski davranış: PS5'e bağlanılır, yalnız altyazı okunur (oyun TV'de oynanır).</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>Dikey çözünürlük: 360, 540, 720, 1080. 1440p/2160p sunulmaz: PS5 Remote Play bunları reddediyor
    /// ("AvCap failed to initialize video", kullanıcının PS5'i, 2026-12-14); chiaki-ng de 1080p'den yukarısını sunmaz. Eski
    /// ayarlarda kalan 1440/2160 <see cref="Sanitized"/> ile 1080 olur.</summary>
    public int Resolution { get; init; } = 1080;
    /// <summary>30 ya da 60.</summary>
    public int Fps { get; init; } = 60;
    /// <summary>Mbit/sn; 0 otomatik (çözünürlüğün varsayılanı). En çok 100.</summary>
    public int BitrateMbps { get; init; }
    public PlayCodec Codec { get; init; } = PlayCodec.H265;
    /// <summary>Kenarsız tam ekran (F11, Alt+Enter ya da çift tıklamayla da değişir).</summary>
    public bool Fullscreen { get; init; }
    public PlayUpscale Upscale { get; init; } = PlayUpscale.Auto;
    /// <summary>Lanczos keskinleştirmesi, 0..100.</summary>
    public int Sharpness { get; init; } = 40;
    public bool VSync { get; init; } = true;
    public bool Audio { get; init; } = true;
    public int Volume { get; init; } = 100;
    public bool Controller { get; init; } = true;
    /// <summary>Klavye kolu taklit eder (oyun penceresi öndeyken).</summary>
    public bool Keyboard { get; init; }
    public bool HardwareDecode { get; init; } = true;
    /// <summary>Pencere başlığında anlık fps, bit hızı, çözücü ve ölçekleyici.</summary>
    public bool ShowStats { get; init; }
    /// <summary>Bağlantı sık koparsa CouchSubs'taki gibi 720p'ye inilsin mi (varsayılan kapalı: seçilen kalite korunur).</summary>
    public bool AutoLowerQuality { get; init; }
    /// <summary>Bilgisayar ekranındaki altyazı oyun penceresinin altına yapışır; pencere taşınınca ya da tam ekrana geçince onunla gelir.</summary>
    public bool SubtitlesOnGameWindow { get; init; } = true;

    public static readonly int[] Resolutions = [360, 540, 720, 1080];
    public const int MaxBitrateMbps = 100;

    /// <summary>Çözünürlüğün varsayılan bit hızı (Mbit/sn); yerel koddaki cs_default_bitrate ile aynı.</summary>
    public static int DefaultBitrateMbps(int height) => height switch
    {
        <= 360 => 2,
        <= 540 => 6,
        <= 720 => 10,
        <= 1080 => 15,
        <= 1440 => 30,
        _ => 50,
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public int EffectiveBitrateMbps => BitrateMbps > 0 ? Math.Min(BitrateMbps, MaxBitrateMbps) : DefaultBitrateMbps(Resolution);

    /// <summary>1440p/2160p H.265 ister: seçim ne olursa olsun H.265 gönderilir.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PlayCodec EffectiveCodec => Resolution > 1080 ? PlayCodec.H265 : Codec;

    public static int Width(int height) => height switch
    {
        360 => 640,
        540 => 960,
        720 => 1280,
        1440 => 2560,
        2160 => 3840,
        _ => 1920,
    };

    public PlaySettings Sanitized() => this with
    {
        Resolution = Resolutions.Contains(Resolution) ? Resolution : 1080,
        Fps = Fps >= 60 ? 60 : 30,
        BitrateMbps = Math.Clamp(BitrateMbps, 0, MaxBitrateMbps),
        Sharpness = Math.Clamp(Sharpness, 0, 100),
        Volume = Math.Clamp(Volume, 0, 100),
    };
}

/// <summary>
/// AçıkAkış oyun penceresi (yerel <c>cs_player</c>): süreç başına bir tane, ilk oynamada açılır ve yeniden bağlanmalarda
/// kapanmaz. Görüntü D3D11 ile gösterilir (D3D11VA donanım çözme, RTX Video Super Resolution / Lanczos), ses WASAPI ile
/// çalınır, DualSense/DualShock SDL3 ile okunur.
/// </summary>
public sealed unsafe class GamePlayer
{
    private static readonly Lock CreateLock = new();
    private static GamePlayer? shared;
    private readonly GCHandle handle;
    private nint native;
    private PlaySettings settings;

    /// <summary>Kullanıcı oyun penceresini kapattı (iş parçacığı havuzunda).</summary>
    public event Action? Closed;
    /// <summary>Herhangi bir oyun penceresi kapatıldı (uygulama denetçisi dinler: oynama, dolayısıyla çeviri durur).</summary>
    public static event Action? WindowClosed;
    /// <summary>Durum metni (ekran kartı · kodlayıcı · çözücü · ölçekleyici).</summary>
    public event Action<string>? StatusChanged;
    /// <summary>Bağlı kollar (sayı, adlar).</summary>
    public event Action<int, string>? ControllersChanged;
    public event Action<bool>? FullscreenChanged;

    public string Status { get; private set; } = "";
    public string Controllers { get; private set; } = "";
    public int ControllerCount { get; private set; }

    private GamePlayer(PlaySettings settings)
    {
        this.settings = settings.Sanitized();
        IsFullscreen = this.settings.Fullscreen;
        handle = GCHandle.Alloc(this);
    }

    /// <summary>Açık oyun penceresi (henüz açılmadıysa null).</summary>
    public static GamePlayer? Current
    {
        get { lock (CreateLock) return shared; }
    }

    /// <summary>Oyun penceresini döndürür; yoksa açar. Açılamazsa (ekran kartı/DLL sorunu) null.</summary>
    public static GamePlayer? Obtain(PlaySettings settings)
    {
        lock (CreateLock)
        {
            if (shared is { } existing)
            {
                existing.Apply(settings);
                return existing;
            }
            NativeMethods.EnsureInitialized();
            var player = new GamePlayer(settings);
            var config = ToNative(settings);
            delegate* unmanaged[Cdecl]<int, int, byte*, nint, void> eventCallback = &OnEvent;
            delegate* unmanaged[Cdecl]<int, byte*, nint, void> log = &OnLog;
            player.native = NativeMethods.cs_player_create(&config, (nint)eventCallback, (nint)log, GCHandle.ToIntPtr(player.handle));
            if (player.native == 0)
            {
                player.handle.Free();
                RemotePlayLog.Note("AçıkAkış: oyun penceresi açılamadı (D3D11)");
                return null;
            }
            NativeMethods.cs_player_set_title(player.native, "AçıkAkış");
            shared = player;
            return player;
        }
    }

    internal nint Native => native;
    public PlaySettings Settings => settings;

    /// <summary>Pencerenin şu anki kipi (F11 / Alt+Enter / çift tıkla da değişir).</summary>
    public bool IsFullscreen { get; private set; }

    public void Apply(PlaySettings value)
    {
        var previous = settings;
        settings = value.Sanitized();
        if (native == 0) return;
        var config = ToNative(settings);
        // Ayarlardaki tam ekran seçimi değişmediyse kullanıcının pencerede (F11) seçtiği kip korunur; yoksa ses düzeyi gibi
        // başka bir ayar değişince pencere ayarlardaki kipe zıplardı.
        if (previous.Fullscreen == settings.Fullscreen) config.Fullscreen = IsFullscreen ? 1 : 0;
        IsFullscreen = config.Fullscreen != 0;
        NativeMethods.cs_player_set_config(native, &config);
    }

    public void Show(bool show)
    {
        if (native != 0) NativeMethods.cs_player_show(native, show ? 1 : 0);
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (native != 0) NativeMethods.cs_player_set_fullscreen(native, fullscreen ? 1 : 0);
    }

    public void SetTitle(string title)
    {
        if (native != 0) NativeMethods.cs_player_set_title(native, title);
    }

    /// <summary>Uygulama kapanırken: pencere, ses ve kol iş parçacıkları kapanır.</summary>
    public static void Shutdown()
    {
        GamePlayer? player;
        lock (CreateLock)
        {
            player = shared;
            shared = null;
        }
        if (player is null || player.native == 0) return;
        NativeMethods.cs_player_destroy(player.native);
        player.native = 0;
        player.handle.Free();
    }

    private static NativeMethods.PlayerConfig ToNative(PlaySettings s) => new()
    {
        Upscale = (int)s.Upscale,
        Sharpness = s.Sharpness,
        Fullscreen = s.Fullscreen ? 1 : 0,
        VSync = s.VSync ? 1 : 0,
        Audio = s.Audio ? 1 : 0,
        Volume = s.Volume,
        Controller = s.Controller ? 1 : 0,
        Keyboard = s.Keyboard ? 1 : 0,
        HardwareDecode = s.HardwareDecode ? 1 : 0,
        ShowStats = s.ShowStats ? 1 : 0,
    };

    private static GamePlayer? From(nint user) => user == 0 ? null : GCHandle.FromIntPtr(user).Target as GamePlayer;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvent(int eventType, int value, byte* text, nint user)
    {
        try
        {
            if (From(user) is not { } player) return;
            var message = NativeMethods.Utf8(text) ?? "";
            switch (eventType)
            {
                case 1:
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        player.Closed?.Invoke();
                        WindowClosed?.Invoke();
                    });
                    break;
                case 2:
                    player.Status = message;
                    ThreadPool.QueueUserWorkItem(_ => player.StatusChanged?.Invoke(message));
                    break;
                case 3:
                    player.Controllers = message;
                    player.ControllerCount = value;
                    ThreadPool.QueueUserWorkItem(_ => player.ControllersChanged?.Invoke(value, message));
                    break;
                case 4:
                    player.IsFullscreen = value != 0;
                    ThreadPool.QueueUserWorkItem(_ => player.FullscreenChanged?.Invoke(value != 0));
                    break;
            }
        }
        catch (Exception error) { RemotePlayLog.Write(0, $"player event: {error.Message}"); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLog(int level, byte* message, nint user)
    {
        try { RemotePlayLog.Write(level, NativeMethods.Utf8(message)); }
        catch { /* günlük satırı kaybolabilir */ }
    }
}

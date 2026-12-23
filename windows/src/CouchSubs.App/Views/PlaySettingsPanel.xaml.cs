// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CouchSubs.RemotePlay;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>
/// AçıkAkış › Ayarlar › Yayın ve Oyun. Her değişiklik hemen kaydedilir; pencere ayarları (büyütme, ses, kol, tam ekran…)
/// oynarken anında uygulanır, akış ayarları (çözünürlük, FPS, bit hızı, kodlayıcı) PS5 bağlantısını yeni profille yeniden kurar
/// (bkz. AppController.Settings).
/// </summary>
public partial class PlaySettingsPanel : UserControl
{
    private AppController? controller;
    private bool loading = true;
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public PlaySettingsPanel()
    {
        InitializeComponent();
        statusTimer.Tick += (_, _) => ShowStatus();
        Loaded += (_, _) => { ShowStatus(); statusTimer.Start(); };
        Unloaded += (_, _) => statusTimer.Stop();
    }

    internal void Attach(AppController controller)
    {
        this.controller = controller;
        Show(controller.Settings.Play);
        ShowStatus();
    }

    private void Show(PlaySettings play)
    {
        play = play.Sanitized(); // eski ayardaki 1440p/4K 1080p olarak görünür (bağlanırken de öyle istenir)
        loading = true;
        PlayEnabled.IsChecked = play.Enabled;
        Check(ResolutionGroup, play.Resolution.ToString(CultureInfo.InvariantCulture));
        Check(FpsGroup, play.Fps.ToString(CultureInfo.InvariantCulture));
        Check(CodecGroup, play.EffectiveCodec.ToString());
        Bitrate.Value = play.BitrateMbps;
        AutoLower.IsChecked = play.AutoLowerQuality;
        UpscaleChoice.SelectedItem = UpscaleChoice.Items.Cast<ComboBoxItem>().FirstOrDefault(item => (string)item.Tag == play.Upscale.ToString());
        Sharpness.Value = play.Sharpness;
        HardwareDecode.IsChecked = play.HardwareDecode;
        VSync.IsChecked = play.VSync;
        ShowStats.IsChecked = play.ShowStats;
        Fullscreen.IsChecked = play.Fullscreen;
        SubtitlesOnGame.IsChecked = play.SubtitlesOnGameWindow;
        Audio.IsChecked = play.Audio;
        Volume.Value = play.Volume;
        Controller.IsChecked = play.Controller;
        Keyboard.IsChecked = play.Keyboard;
        ShowValues(play);
        loading = false;
    }

    private static void Check(Panel group, string tag)
    {
        foreach (var button in group.Children.OfType<RadioButton>())
            button.IsChecked = (string)button.Tag == tag;
    }

    /// <summary>Kaydırıcı değerleri ve seçime bağlı denetimler.</summary>
    private void ShowValues(PlaySettings play)
    {
        BitrateValue.Text = play.BitrateMbps > 0
            ? $"{play.BitrateMbps} Mbit/sn"
            : $"Otomatik ({PlaySettings.DefaultBitrateMbps(play.Resolution)} Mbit/sn)";
        SharpnessValue.Text = $"%{play.Sharpness}";
        VolumeValue.Text = $"%{play.Volume}";
        // 1440p ve 4K yalnız H.265 ile: kodlayıcı seçimi o zaman kilitli.
        CodecGroup.IsEnabled = play.Resolution <= 1080;
        Sharpness.IsEnabled = play.Upscale != PlayUpscale.Off;
        Volume.IsEnabled = play.Audio;
        var on = play.Enabled ? 1.0 : 0.5;
        QualityCard.Opacity = on;
    }

    private void Change(Func<PlaySettings, PlaySettings> change)
    {
        if (loading || controller is null) return;
        var settings = controller.Settings;
        var play = change(settings.Play).Sanitized();
        if (play == settings.Play) return;
        controller.Settings = settings with { Play = play };
        loading = true;
        // Çözünürlük H.265'i zorunlu kıldıysa kodlayıcı düğmesi de güncellenir.
        Check(CodecGroup, play.EffectiveCodec.ToString());
        loading = false;
        ShowValues(play);
    }

    private static bool On(object sender) => sender is ToggleButton { IsChecked: true };

    private static string TagOf(object sender) => sender is FrameworkElement { Tag: string tag } ? tag : "";

    private void OnEnabled(object sender, RoutedEventArgs e) => Change(p => p with { Enabled = On(sender) });

    private void OnResolution(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(TagOf(sender), CultureInfo.InvariantCulture, out var height)) Change(p => p with { Resolution = height });
    }

    private void OnFps(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(TagOf(sender), CultureInfo.InvariantCulture, out var fps)) Change(p => p with { Fps = fps });
    }

    private void OnCodec(object sender, RoutedEventArgs e)
    {
        if (Enum.TryParse<PlayCodec>(TagOf(sender), out var codec)) Change(p => p with { Codec = codec });
    }

    /// <summary>Bit hızı kaydırıcısı bırakıldıktan kısa süre sonra kaydedilir: oynarken her adımda PS5 bağlantısı yeniden
    /// kurulmasın.</summary>
    private DispatcherTimer? bitrateDelay;

    private void OnBitrate(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading || controller is null) return;
        var mbps = (int)Math.Round(e.NewValue);
        BitrateValue.Text = mbps > 0
            ? $"{mbps} Mbit/sn"
            : $"Otomatik ({PlaySettings.DefaultBitrateMbps(controller.Settings.Play.Resolution)} Mbit/sn)";
        if (bitrateDelay is null)
        {
            bitrateDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            bitrateDelay.Tick += (_, _) =>
            {
                bitrateDelay.Stop();
                var value = (int)Math.Round(Bitrate.Value);
                Change(p => p with { BitrateMbps = value });
            };
        }
        bitrateDelay.Stop();
        bitrateDelay.Start();
    }

    private void OnAutoLower(object sender, RoutedEventArgs e) => Change(p => p with { AutoLowerQuality = On(sender) });

    private void OnUpscale(object sender, SelectionChangedEventArgs e)
    {
        if (UpscaleChoice.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<PlayUpscale>(tag, out var mode))
            Change(p => p with { Upscale = mode });
    }

    private void OnSharpness(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        Change(p => p with { Sharpness = (int)Math.Round(e.NewValue) });

    private void OnHardwareDecode(object sender, RoutedEventArgs e) => Change(p => p with { HardwareDecode = On(sender) });
    private void OnVSync(object sender, RoutedEventArgs e) => Change(p => p with { VSync = On(sender) });
    private void OnShowStats(object sender, RoutedEventArgs e) => Change(p => p with { ShowStats = On(sender) });

    private void OnFullscreen(object sender, RoutedEventArgs e) => Change(p => p with { Fullscreen = On(sender) });
    private void OnSubtitlesOnGame(object sender, RoutedEventArgs e) => Change(p => p with { SubtitlesOnGameWindow = On(sender) });

    private void OnAudio(object sender, RoutedEventArgs e) => Change(p => p with { Audio = On(sender) });

    private void OnVolume(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        Change(p => p with { Volume = (int)Math.Round(e.NewValue) });

    private void OnController(object sender, RoutedEventArgs e) => Change(p => p with { Controller = On(sender) });
    private void OnKeyboard(object sender, RoutedEventArgs e) => Change(p => p with { Keyboard = On(sender) });

    /// <summary>Oyun penceresinin durumu: ekran kartı, kodlayıcı, çözücü, büyütme; bağlı kollar.</summary>
    private void ShowStatus()
    {
        var player = GamePlayer.Current;
        EngineStatus.Text = player is { Status: { Length: > 0 } status }
            ? status
            : "DirectX 11 · oyun penceresi ilk bağlantıda açılır (ekran kartı ve çözücü o zaman burada görünür).";
        ControllerStatus.Text = player is null
            ? "Oyun penceresi açılınca kollar burada listelenir. DualSense'i USB kabloyla ya da Bluetooth ile bağlayın."
            : player.ControllerCount > 0 ? player.Controllers : "Bağlı kol yok. DualSense'i USB kabloyla ya da Bluetooth ile bağlayın.";
    }
}

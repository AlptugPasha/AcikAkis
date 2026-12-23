// SPDX-License-Identifier: AGPL-3.0-only

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CouchSubs.App.Controls;
using CouchSubs.RemotePlay;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>AçıkAkış "Uzaktan Oynatma" sekmesi (bkz. PlayView.xaml).</summary>
public partial class PlayView : UserControl
{
    private readonly AppController controller;
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool loading;

    public PlayView(AppController controller)
    {
        this.controller = controller;
        InitializeComponent();
        tick.Tick += (_, _) => ShowPlayer();
        Loaded += (_, _) =>
        {
            controller.PropertyChanged += OnChanged;
            tick.Start();
            ShowAll();
        };
        Unloaded += (_, _) =>
        {
            controller.PropertyChanged -= OnChanged;
            tick.Stop();
        };
        ShowAll();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.CheckAccess()) ShowAll();
        else Dispatcher.BeginInvoke(ShowAll);
    }

    private void ShowAll()
    {
        ShowConsole();
        ShowSwitches();
        ShowPlayer();
    }

    private void ShowConsole()
    {
        var console = controller.Console;
        var kind = console is { } registered ? ConsoleTarget.Name(registered.Kind) : "PS5";
        Kind.Text = kind == "PS4" ? "PLAYSTATION 4" : "PLAYSTATION 5";
        ConsoleName.Text = console?.Name is { Length: > 0 } name ? name : console is null ? "PS5 kurulmadı" : kind;
        Address.Text = console is null ? "" : PlayViewText.Address(console.Host);

        var view = PlayViewText.State(console is not null && controller.CanStart, controller.IsStarting, controller.IsRunning, controller.Ps5Tone);
        StateText.Text = view.Text;
        StateDot.SetResourceReference(Shape.FillProperty, view.Tone switch
        {
            StatusTone.Good => "successBrush",
            StatusTone.Warning => "liveBrush",
            _ => "faintBrush",
        });
        ConnectButton.Content = view.Button;
        ConnectButton.SetResourceReference(StyleProperty, controller.IsRunning ? "LiveButton" : "PrimaryButton");
        ConnectButton.IsEnabled = !controller.IsStarting && (controller.IsRunning || controller.CanStart) && !controller.IsXbox;
        ConnectHint.Text = controller.IsXbox ? "Uzaktan oynatma yalnız PlayStation için."
            : console is null ? "Önce Ayarlar › Cihazlar'dan PS5'i eşleştir."
            : controller.IsRunning ? "Bağlantıyı kesince altyazı da durur."
            : "PS5 dinlenme modundaysa uyandırılır; oyun ve altyazı birlikte başlar.";
    }

    private void ShowSwitches()
    {
        loading = true;
        var play = controller.Settings.Play;
        FullscreenSwitch.IsChecked = play.Fullscreen;
        SubtitlesSwitch.IsChecked = play.SubtitlesOnGameWindow;
        ControllerSwitch.IsChecked = play.Controller;
        var effective = play.Sanitized();
        ResolutionValue.Text = PlayViewText.Resolution(effective.Resolution);
        FpsValue.Text = $"{effective.Fps} fps";
        BitrateValue.Text = play.BitrateMbps > 0 ? $"{effective.EffectiveBitrateMbps} Mbps" : $"{effective.EffectiveBitrateMbps} Mbps (otomatik)";
        CodecValue.Text = effective.EffectiveCodec == PlayCodec.H265 ? "H.265 (HEVC)" : "H.264";
        loading = false;
    }

    private void ShowPlayer()
    {
        var player = GamePlayer.Current;
        EngineValue.Text = player is { Status: { Length: > 0 } status }
            ? status
            : "Bağlanınca burada görünür: DirectX 11 · D3D11VA donanım çözme · RTX Video Super Resolution ya da Lanczos.";
        PadValue.Text = player is null
            ? "Bağlanınca bağlı kollar burada listelenir."
            : player.ControllerCount > 0 ? player.Controllers : "Bağlı kol yok. DualSense'i USB kabloyla ya da Bluetooth ile bağla.";
        var open = controller.IsRunning && player is not null;
        ShowWindowButton.IsEnabled = open;
        FullscreenButton.IsEnabled = open;
        FullscreenButton.Content = player?.IsFullscreen == true ? "Pencereye Dön" : "Kenarsız Tam Ekran";
    }

    private async void OnConnect(object sender, RoutedEventArgs e)
    {
        var starting = !controller.IsRunning;
        try
        {
            if (starting) await controller.StartAsync();
            else controller.Stop();
        }
        catch (Exception error)
        {
            StartupGuard.Log(starting ? "PS5'e bağlanılamadı" : "Bağlantı kesilemedi", error);
            StartupGuard.Show(Application.Current, StartupGuard.ErrorMessage(error));
        }
    }

    private void OnShowWindow(object sender, RoutedEventArgs e) => GamePlayer.Current?.Show(true);

    private void OnFullscreen(object sender, RoutedEventArgs e)
    {
        if (GamePlayer.Current is not { } player) return;
        player.Show(true);
        player.SetFullscreen(!player.IsFullscreen);
        ShowPlayer();
    }

    private void OnSettings(object sender, RoutedEventArgs e) => ShellWindow.Navigate(ShellTab.Settings, SettingsDestination.Play);

    private void OnSwitch(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        var play = controller.Settings.Play with
        {
            Fullscreen = FullscreenSwitch.IsChecked == true,
            SubtitlesOnGameWindow = SubtitlesSwitch.IsChecked == true,
            Controller = ControllerSwitch.IsChecked == true,
        };
        controller.Settings = controller.Settings with { Play = play };
    }
}

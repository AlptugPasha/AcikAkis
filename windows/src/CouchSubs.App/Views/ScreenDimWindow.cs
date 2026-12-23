// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>
/// "Ekranı Karart" (#1584): CouchSubs'ın ana penceresinin bulunduğu ekranı (çoklu monitörde yalnız o ekranı) örten kenarsız
/// siyah pencere. Görev çubuğunu da örter; altyazı penceresi ve üstte duran öbür CouchSubs pencereleri onun üstüne alınır
/// (altyazı görünür kalsın), başka ekrandakiler hiç örtülmez. Tıklayınca ya da bir tuşa basınca ekran açılır. Bilgisayarın
/// uyuması çeviri sürerken zaten engellenir (SleepGuard); donanım parlaklığı değişmez. Durum AppController.ScreenDimmed,
/// kural ScreenDimmer (Mac, iPhone, Android ile aynı).
/// </summary>
internal sealed partial class ScreenDimWindow : Window
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor; public NativeRect Work; public uint Flags; }

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    private readonly AppController controller;
    private readonly Window owner;
    private readonly TextBlock hint;
    private readonly Canvas canvas = new();

    /// <summary>Denetleyicinin ScreenDimmed değişince siyah pencereyi açar ve kapatır.</summary>
    public static void Attach(AppController controller, Window owner)
    {
        ScreenDimWindow? shown = null;
        controller.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppController.ScreenDimmed)) return;
            owner.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (controller.ScreenDimmed && shown is null)
                    {
                        shown = new ScreenDimWindow(controller, owner);
                        shown.Show();
                    }
                    else if (!controller.ScreenDimmed && shown is not null)
                    {
                        var closing = shown;
                        shown = null;
                        closing.Close();
                    }
                }
                catch (Exception error)
                {
                    // Pencere açılamadıysa ekran kararmaz; çeviri etkilenmez.
                    StartupGuard.Log("Karartma penceresi açılamadı", error);
                    shown = null;
                    controller.WakeScreen(ScreenDimmer.WakeReason.Touch);
                }
            });
        };
    }

    private ScreenDimWindow(AppController controller, Window owner)
    {
        this.controller = controller;
        this.owner = owner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = true;
        Title = "AçıkAkış";
        Cursor = Cursors.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Önce ana pencerenin köşesine konur (aynı ekranda açılsın); asıl boyut tutamak kurulunca ekranın piksel sınırıyla.
        Left = owner.Left;
        Top = owner.Top;
        Width = Math.Max(1, owner.ActualWidth);
        Height = Math.Max(1, owner.ActualHeight);

        hint = new TextBlock
        {
            Text = Localizer.Current["Click or press a key to wake"],
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)),
        };
        canvas.Children.Add(hint);
        Content = canvas;

        SourceInitialized += (_, _) => CoverOwnerScreen();
        Loaded += (_, _) =>
        {
            PlaceHint();
            Activate();
            Keyboard.Focus(this);
            RaiseCouchSubsWindows();
            // Yazı birkaç saniye görünür, sonra söner.
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(Theme.Motion.AnimationsEnabled ? 1 : 0.1))
            {
                BeginTime = TimeSpan.FromSeconds(ScreenDimmer.HintSeconds),
            };
            hint.BeginAnimation(OpacityProperty, fade);
        };
        SizeChanged += (_, _) => PlaceHint();
        MouseDown += (_, _) => Wake();
        KeyDown += (_, _) => Wake();
        // Başka bir pencere (Alt+Tab, bildirim) öne geçti: siyah pencere üstte kalır, tıklayınca yine açılır.
    }

    private void Wake() => controller.WakeScreen(ScreenDimmer.WakeReason.Touch);

    /// <summary>Ana pencerenin bulunduğu ekranın tamamı (görev çubuğu dahil), fiziksel piksellerle.</summary>
    private void CoverOwnerScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        var monitor = MonitorFromWindow(ownerHandle != IntPtr.Zero ? ownerHandle : handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
        var area = info.Monitor;
        SetWindowPos(handle, HwndTopmost, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0);
    }

    /// <summary>Altyazı penceresi ve öbür üstte duran CouchSubs pencereleri siyah pencerenin üstüne alınır.</summary>
    private void RaiseCouchSubsWindows()
    {
        foreach (Window window in Application.Current.Windows)
        {
            if (ReferenceEquals(window, this) || !window.Topmost || !window.IsVisible) continue;
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero) SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    /// <summary>Yazının yeri her karartmada değişir (OLED'de aynı yer yanmasın).</summary>
    private void PlaceHint()
    {
        hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var spot = controller.DimHintSpot;
        Canvas.SetLeft(hint, Math.Max(0, ActualWidth * spot.X - hint.DesiredSize.Width / 2));
        Canvas.SetTop(hint, Math.Max(0, ActualHeight * spot.Y - hint.DesiredSize.Height / 2));
    }
}

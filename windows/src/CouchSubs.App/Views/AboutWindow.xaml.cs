// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using CouchSubs.App.Theme;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

public partial class AboutWindow : Window
{
    internal AboutWindow()
    {
        InitializeComponent();
        // Derleme sürümü (AssemblyVersion) ön sürüm ekini taşımaz: 0.1.0-beta.38 "0.1.0" görünüyordu. Etiketteki sürüm
        // InformationalVersion'dadır; güncelleme denetimi de onu kullanır.
        Version.Text = AppVersion.Current(Assembly.GetEntryAssembly() ?? typeof(AboutWindow).Assembly);
        SourceButton.Tag = ProjectLinks.Repository;
        SourceButton.Visibility = ProjectLinks.Repository is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public static void Open(Window? owner) => OwnedWindow.Show(owner, () => new AboutWindow());

    private void OnLink(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url })
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    /// <summary>Uygulamanın yanındaki lisans metnini Not Defteri'nde açar.</summary>
    private void OnFile(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string name }) return;
        var path = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path } });
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

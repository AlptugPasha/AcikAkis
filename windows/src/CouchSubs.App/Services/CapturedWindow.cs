// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.App.Services;

/// <summary>
/// Şu an okunan pencere ve son karesinin boyu (<see cref="RemotePlayWindowStream"/> yazar). Bilgisayar ekranında yerinde
/// çevrilen öğeler bu pencerenin üstüne hizalanır (<see cref="Views.GameWindowOverlay"/>; #1479). Kare iş parçacığından
/// yazılır, arayüzden okunur; kayıt tek parça değiştirilir.
/// </summary>
internal static class CapturedWindow
{
    internal sealed record Info(IntPtr Window, int FrameWidth, int FrameHeight);

    private static Info? current;

    public static Info? Current => Volatile.Read(ref current);

    /// <summary>Pencereden bir kare okundu (aynı pencere ve boyda kayıt yenilenmez).</summary>
    public static void Delivered(IntPtr window, int width, int height)
    {
        var known = Volatile.Read(ref current);
        if (known is not null && known.Window == window && known.FrameWidth == width && known.FrameHeight == height) return;
        Volatile.Write(ref current, new Info(window, width, height));
    }

    /// <summary>Pencerenin okunması bitti; kayıt başka pencereye geçmişse dokunulmaz.</summary>
    public static void Ended(IntPtr window)
    {
        var known = Volatile.Read(ref current);
        if (known is not null && known.Window == window) Interlocked.CompareExchange(ref current, null, known);
    }
}

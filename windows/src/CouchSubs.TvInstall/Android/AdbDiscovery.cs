// SPDX-License-Identifier: AGPL-3.0-only

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CouchSubs.TvInstall.Android;

/// <summary>
/// Kablosuz hata ayıklamanın bağlantı portunu ağdan bulur (#1433): Android 11+ TV, Kablosuz hata ayıklama açıkken
/// <c>_adb-tls-connect._tcp.local</c> hizmetini mDNS ile duyurur (adb'nin "adb mdns services"i). Formda yalnız IP yazılınca
/// port bununla doldurulur. Sorgu hem mDNS grubuna hem doğrudan TV'ye (5353) bu bilgisayarın rastgele portundan gider; RFC
/// 6762 §6.7 gereği yanıt doğrudan bu porta gelir. Eşleme penceresinin (<c>_adb-tls-pairing</c>) portu bağlantı portu sayılmaz.
/// Mac/iPhone (CouchSubsCore AdbDiscovery) ve Android (AdbDiscovery.kt) ile aynı sorgu ve okuma (ortak deneme dosyası
/// adb-mdns.json).
/// </summary>
public static class AdbDiscovery
{
    public const string Service = "_adb-tls-connect._tcp.local";
    private static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);

    /// <summary>Formda port yoksa ne kadar beklenir: TV birkaç yüz ms içinde yanıtlar.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    /// <summary>PTR sorgusu (_adb-tls-connect._tcp.local, IN).</summary>
    public static byte[] Query(ushort id = 0)
    {
        var packet = new List<byte> { (byte)(id >> 8), (byte)id, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in Service.Split('.'))
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }
        packet.AddRange([0, 0, 12, 0, 1]);
        return [.. packet];
    }

    /// <summary>
    /// Yanıttan bu TV'nin bağlantı portu: <c>_adb-tls-connect</c> hizmetinin SRV kaydı ve yanıt bu TV'den geldiyse (ya da
    /// pakette bu TV'nin A kaydı varsa) o portu; yoksa null. Bozuk paket null döner.
    /// </summary>
    public static int? ConnectPort(byte[] packet, string source, string host)
    {
        try
        {
            if (packet.Length < 12) return null;
            int questions = packet[4] << 8 | packet[5];
            int records = (packet[6] << 8 | packet[7]) + (packet[8] << 8 | packet[9]) + (packet[10] << 8 | packet[11]);
            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                ReadName(packet, ref offset);
                offset += 4;
            }
            int? port = null;
            var fromTv = source == host;
            for (var i = 0; i < records; i++)
            {
                var name = ReadName(packet, ref offset);
                if (offset + 10 > packet.Length) return null;
                int type = packet[offset] << 8 | packet[offset + 1];
                int length = packet[offset + 8] << 8 | packet[offset + 9];
                offset += 10;
                if (offset + length > packet.Length) return null;
                if (type == 33 && length >= 6 && name.EndsWith("." + Service, StringComparison.OrdinalIgnoreCase))
                    port ??= packet[offset + 4] << 8 | packet[offset + 5];
                else if (type == 1 && length == 4 && $"{packet[offset]}.{packet[offset + 1]}.{packet[offset + 2]}.{packet[offset + 3]}" == host)
                    fromTv = true;
                offset += length;
            }
            return fromTv && port is > 0 ? port : null;
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static string ReadName(byte[] packet, ref int offset)
    {
        var labels = new List<string>();
        var position = offset;
        var jumped = false;
        for (var hops = 0; hops < 64; hops++)
        {
            int length = packet[position];
            if (length == 0)
            {
                if (!jumped) offset = position + 1;
                return string.Join('.', labels);
            }
            if ((length & 0xC0) == 0xC0)
            {
                var target = (length & 0x3F) << 8 | packet[position + 1];
                if (!jumped) offset = position + 2;
                jumped = true;
                position = target;
                continue;
            }
            labels.Add(Encoding.ASCII.GetString(packet, position + 1, length));
            position += 1 + length;
        }
        throw new IndexOutOfRangeException("ad çok uzun");
    }

    /// <summary>
    /// TV'nin (<paramref name="host"/>) kablosuz hata ayıklama bağlantı portunu mDNS ile arar; bulunamazsa null.
    /// <paramref name="targets"/> testler içindir (sahte yanıtlayıcı); verilmezse mDNS grubu ve TV'nin 5353'ü.
    /// </summary>
    public static async Task<int?> FindConnectPortAsync(string host, TimeSpan? timeout = null,
        IReadOnlyList<IPEndPoint>? targets = null, CancellationToken cancellationToken = default)
    {
        if (!IPAddress.TryParse(host, out var address))
        {
            try { address = (await Dns.GetHostAddressesAsync(host, cancellationToken)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
            catch (SocketException) { return null; }
            if (address is null) return null;
        }
        var ip = address.ToString();
        targets ??= [Group, new IPEndPoint(address, 5353)];
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var query = Query();
        var stop = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        // UDP kaybolabilir: yarım saniyede bir yeniden sorulur.
        while (DateTime.UtcNow < stop)
        {
            foreach (var target in targets)
            {
                try { await udp.SendAsync(query, target, cancellationToken); }
                catch (SocketException) { /* grup ya da TV erişilemiyorsa öbürü denenir */ }
            }
            using var slice = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var left = stop - DateTime.UtcNow;
            slice.CancelAfter(left < TimeSpan.FromMilliseconds(500) ? (left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1)) : TimeSpan.FromMilliseconds(500));
            try
            {
                while (true)
                {
                    UdpReceiveResult reply;
                    try { reply = await udp.ReceiveAsync(slice.Token); }
                    catch (SocketException) { continue; } // Windows: ICMP "port kapalı" bir sonraki okumada hata olur
                    if (ConnectPort(reply.Buffer, reply.RemoteEndPoint.Address.ToString(), ip) is { } port) return port;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        }
        return null;
    }
}

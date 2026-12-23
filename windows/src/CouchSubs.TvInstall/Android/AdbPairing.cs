// SPDX-License-Identifier: AGPL-3.0-only

using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Tls;

namespace CouchSubs.TvInstall.Android;

/// <summary>
/// Android 11 ve sonrasının "Kablosuz hata ayıklama › Cihazı eşleme kodu ile eşle" eşleştirmesi (AOSP
/// packages/modules/adb pairing_connection, pairing_auth): TLS 1.3 üstünde, TV'nin gösterdiği 6 haneli kod ve TLS'ten
/// dışa aktarılan 64 bayt şifre olarak SPAKE2'ye verilir; çıkan anahtarla (HKDF-SHA256, AES-128-GCM) iki taraf açık
/// anahtarlarını şifreli değiş tokuş eder. Sonra TV bu bilgisayarın anahtarını tanır ve bağlantı portunda TLS'le
/// kabul eder. Telefonlardaki AdbPairing.kt ve iPhone'daki AdbPairing ile aynı.
/// </summary>
public static class AdbPairing
{
    private const byte HeaderVersion = 1;
    internal const byte Spake2Message = 0, PeerInfoMessage = 1;
    internal const int PeerInfoSize = 8192;
    private const byte RsaPublicKey = 0;

    /// <summary>Eşleştirme portuna bağlanır ve kodla eşleşir. Kod yanlışsa <see cref="AndroidInstallError.PairingFailed"/>.</summary>
    public static async Task PairAsync(string host, int port, string code, RSA key, CancellationToken cancellationToken = default)
    {
        using var tcp = new TcpClient { NoDelay = true };
        try
        {
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connect.CancelAfter(TimeSpan.FromSeconds(5));
            await tcp.ConnectAsync(host, port, connect.Token);
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new AndroidInstallException(AndroidInstallError.Unreachable, $"eşleme {host}:{port}: {error.Message}");
        }
        var network = tcp.GetStream();
        network.ReadTimeout = network.WriteTimeout = 15000;
        using var _ = cancellationToken.Register(() => tcp.Dispose());
        await Task.Run(() => Pair(network, code, key), cancellationToken);
    }

    /// <summary>Kodun yalnız rakamları (TV "123 456" gibi gösterebilir).</summary>
    public static string Digits(string code) => new([.. code.Where(char.IsAsciiDigit)]);

    /// <summary>Akış üstünde eşleştirme (testler sahte TV ile çağırır).</summary>
    internal static void Pair(Stream transport, string code, RSA key)
    {
        var (tls, client) = AdbTlsClient.Connect(transport, key, AndroidInstallError.PairingFailed);
        try
        {
            var exported = client.ExportedKeyingMaterial
                ?? throw new AndroidInstallException(AndroidInstallError.PairingFailed, "TLS anahtar dışa aktarımı yok");
            var password = Encoding.ASCII.GetBytes(Digits(code)).Concat(exported).ToArray();

            var spake = new Spake2(alice: true, password);
            WritePacket(tls, Spake2Message, spake.Message);
            var theirs = ReadPacket(tls, Spake2Message);
            var keyMaterial = spake.Finish(theirs)
                ?? throw new AndroidInstallException(AndroidInstallError.PairingFailed, "geçersiz SPAKE2 mesajı");
            using var cipher = new PairingCipher(keyMaterial);

            var peerInfo = new byte[PeerInfoSize];
            peerInfo[0] = RsaPublicKey;
            Encoding.ASCII.GetBytes(AdbConnection.PublicKeyString(key)).CopyTo(peerInfo, 1);
            WritePacket(tls, PeerInfoMessage, cipher.Encrypt(peerInfo));
            // Kod yanlışsa TV'nin anahtarı farklıdır; gelen bilgi çözülemez (gerçek adbd çoğunlukla bağlantıyı kapatır).
            var answer = ReadPacket(tls, PeerInfoMessage);
            if (cipher.Decrypt(answer) is null)
                throw new AndroidInstallException(AndroidInstallError.PairingFailed, "eşleştirme kodu yanlış");
        }
        finally
        {
            try { tls.Dispose(); } catch (IOException) { /* TV kapattı */ }
        }
    }

    internal static void WritePacket(Stream stream, byte type, byte[] payload)
    {
        var header = new byte[6];
        header[0] = HeaderVersion;
        header[1] = type;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(2), (uint)payload.Length);
        stream.Write(header);
        stream.Write(payload);
        stream.Flush();
    }

    internal static byte[] ReadPacket(Stream stream, byte expectedType)
    {
        var header = new byte[6];
        try
        {
            stream.ReadExactly(header);
        }
        catch (Exception error) when (error is EndOfStreamException or IOException or TlsException)
        {
            // TV yanlış kodda bağlantıyı kapatır.
            throw new AndroidInstallException(AndroidInstallError.PairingFailed, $"TV eşleştirmeyi kapattı: {error.Message}");
        }
        var length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(2));
        if (header[0] != HeaderVersion || header[1] != expectedType || length > PeerInfoSize * 2)
            throw new AndroidInstallException(AndroidInstallError.PairingFailed, $"beklenmeyen eşleştirme paketi {header[0]}/{header[1]}/{length}");
        var payload = new byte[length];
        stream.ReadExactly(payload);
        return payload;
    }

    /// <summary>adb'nin Aes128Gcm'i: HKDF-SHA256 ("adb pairing_auth aes-128-gcm key"), her yönde 0'dan sayan nonce.</summary>
    internal sealed class PairingCipher : IDisposable
    {
        private readonly AesGcm aes;
        private ulong encrypted, decrypted;

        public PairingCipher(byte[] keyMaterial)
        {
            var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, keyMaterial, 16, [], "adb pairing_auth aes-128-gcm key"u8.ToArray());
            aes = new AesGcm(key, 16);
        }

        private static byte[] Nonce(ulong sequence)
        {
            var nonce = new byte[12];
            BinaryPrimitives.WriteUInt64LittleEndian(nonce, sequence);
            return nonce;
        }

        public byte[] Encrypt(byte[] plain)
        {
            var output = new byte[plain.Length + 16];
            aes.Encrypt(Nonce(encrypted++), plain, output.AsSpan(0, plain.Length), output.AsSpan(plain.Length));
            return output;
        }

        public byte[]? Decrypt(byte[] sealedData)
        {
            if (sealedData.Length < 16) return null;
            var plain = new byte[sealedData.Length - 16];
            try
            {
                aes.Decrypt(Nonce(decrypted++), sealedData.AsSpan(0, plain.Length), sealedData.AsSpan(plain.Length), plain);
                return plain;
            }
            catch (AuthenticationTagMismatchException)
            {
                return null;
            }
        }

        public void Dispose() => aes.Dispose();
    }
}

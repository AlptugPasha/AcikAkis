// SPDX-License-Identifier: AGPL-3.0-only

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;

namespace CouchSubs.TvInstall.Android;

/// <summary>
/// adb'nin kablosuz hata ayıklamada kullandığı TLS 1.3 istemcisi (BouncyCastle): TV'nin sertifikası denetlenmez
/// (adb de denetlemez), istemci adb RSA anahtarından üretilmiş kendinden imzalı sertifikayla kendini tanıtır; TV
/// bu açık anahtarı eşleştirmede öğrenmiştir. .NET'in SslStream'i macOS'ta TLS 1.3 ve anahtar dışa aktarımı
/// (eşleştirmede gerekir) sunmadığı için BouncyCastle kullanılır. Telefonlardaki AdbTls.kt ve iPhone'daki karşılığıyla aynı.
/// </summary>
internal sealed class AdbTlsClient : DefaultTlsClient
{
    /// <summary>RFC 8446 dışa aktarıcının adb etiketi: AOSP'de <c>"adb-label"</c> ve sizeof, yani sonundaki NUL ile.</summary>
    internal const string ExportedKeyLabel = "adb-label\0";
    internal const int ExportedKeySize = 64;

    private readonly RSA key;
    private readonly byte[] certificate;

    private AdbTlsClient(RSA key) : base(new BcTlsCrypto(new SecureRandom()))
    {
        this.key = key;
        certificate = SelfSignedCertificate(key);
    }

    /// <summary>
    /// Eşleştirme şifresinin TLS parçası (64 bayt). El sıkışma biterken alınıp saklanır: BouncyCastle dışa aktarıcının
    /// sırrını el sıkışmadan sonra silebilir.
    /// </summary>
    public byte[]? ExportedKeyingMaterial { get; private set; }

    /// <summary>Bağlantı kurulur; uygulama verisi için akış döner. TV reddederse <paramref name="failure"/> türünde hata.</summary>
    public static (Stream Stream, AdbTlsClient Client) Connect(Stream transport, RSA key, AndroidInstallError failure)
    {
        var client = new AdbTlsClient(key);
        var protocol = new TlsClientProtocol(transport);
        try
        {
            protocol.Connect(client);
        }
        catch (Exception error) when (error is TlsFatalAlert or TlsFatalAlertReceived or IOException or TlsException)
        {
            throw new AndroidInstallException(failure, $"TLS: {error.Message}");
        }
        return (protocol.Stream, client);
    }

    public override void NotifyHandshakeComplete()
    {
        base.NotifyHandshakeComplete();
        ExportedKeyingMaterial = m_context.ExportKeyingMaterial(ExportedKeyLabel, [], ExportedKeySize);
    }

    protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.Only();

    public override TlsAuthentication GetAuthentication() => new Authentication(this);

    private sealed class Authentication(AdbTlsClient client) : TlsAuthentication
    {
        public void NotifyServerCertificate(TlsServerCertificate serverCertificate) { }

        public TlsCredentials GetClientCredentials(Org.BouncyCastle.Tls.CertificateRequest request)
        {
            var crypto = (BcTlsCrypto)client.Crypto;
            var chain = new Certificate(request.GetCertificateRequestContext(),
                [new CertificateEntry(crypto.CreateCertificate(client.certificate), null)]);
            var privateKey = DotNetUtilities.GetRsaKeyPair(client.key.ExportParameters(true)).Private;
            return new BcDefaultTlsCredentialedSigner(new TlsCryptoParameters(client.m_context), crypto, privateKey, chain,
                SignatureAndHashAlgorithm.rsa_pss_rsae_sha256);
        }
    }

    /// <summary>adb'nin kendi ürettiği gibi: anahtarın kendinden imzalı X.509 sertifikası (DER).</summary>
    internal static byte[] SelfSignedCertificate(RSA key)
    {
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=CouchSubs", key,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        return certificate.RawData;
    }
}

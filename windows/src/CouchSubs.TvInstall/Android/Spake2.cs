// SPDX-License-Identifier: AGPL-3.0-only

using System.Numerics;
using System.Security.Cryptography;

namespace CouchSubs.TvInstall.Android;

/// <summary>
/// edwards25519 noktaları (RFC 8032), yalnız SPAKE2 için; hız gerekmez, eşleştirmede birkaç çarpma yapılır.
/// Genişletilmiş koordinatlar (X:Y:Z:T), a = -1 için birleşik toplama formülü.
/// </summary>
internal readonly struct EdPoint
{
    internal static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    internal static readonly BigInteger D = Mod(-121665 * Inverse(121666));
    /// <summary>Asal mertebeli alt grubun mertebesi.</summary>
    internal static readonly BigInteger L = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
    private static readonly BigInteger SqrtMinusOne = BigInteger.ModPow(2, (P - 1) / 4, P);

    internal static readonly EdPoint Identity = new(0, 1, 1, 0);
    internal static readonly EdPoint Base = FromAffine(RecoverX(Mod(4 * Inverse(5)), false), Mod(4 * Inverse(5)));

    private readonly BigInteger x, y, z, t;

    private EdPoint(BigInteger x, BigInteger y, BigInteger z, BigInteger t)
    {
        this.x = x;
        this.y = y;
        this.z = z;
        this.t = t;
    }

    private static EdPoint FromAffine(BigInteger x, BigInteger y) => new(x, y, 1, Mod(x * y));

    /// <summary>Afin x koordinatı (testler BoringSSL'in yazdığı değerlerle karşılaştırır).</summary>
    internal BigInteger AffineX => Mod(x * Inverse(z));

    internal static BigInteger Mod(BigInteger value)
    {
        var r = value % P;
        return r.Sign < 0 ? r + P : r;
    }

    private static BigInteger Inverse(BigInteger value) => BigInteger.ModPow(Mod(value), P - 2, P);

    public EdPoint Add(EdPoint q)
    {
        var a = Mod((y - x) * (q.y - q.x));
        var b = Mod((y + x) * (q.y + q.x));
        var c = Mod(2 * t * D * q.t);
        var dd = Mod(2 * z * q.z);
        var e = b - a;
        var f = dd - c;
        var g = dd + c;
        var h = b + a;
        return new EdPoint(Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    public EdPoint Negate() => new(Mod(-x), y, z, Mod(-t));

    /// <summary>k·P; k negatif olmayan bir tam sayı (indirgenmesi gerekmez).</summary>
    public EdPoint Multiply(BigInteger k)
    {
        var result = Identity;
        var addend = this;
        while (k.Sign > 0)
        {
            if (!k.IsEven) result = result.Add(addend);
            addend = addend.Add(addend);
            k >>= 1;
        }
        return result;
    }

    public byte[] Encode()
    {
        var inverse = Inverse(z);
        var affineX = Mod(x * inverse);
        var affineY = Mod(y * inverse);
        var bytes = new byte[32];
        affineY.ToByteArray(isUnsigned: true, isBigEndian: false).CopyTo(bytes, 0);
        if (!affineX.IsEven) bytes[31] |= 0x80;
        return bytes;
    }

    /// <summary>32 baytlık kodlamadan nokta; eğri üstünde değilse null.</summary>
    public static EdPoint? Decode(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length != 32) return null;
        var bytes = encoded.ToArray();
        var sign = (bytes[31] & 0x80) != 0;
        bytes[31] &= 0x7f;
        var yValue = new BigInteger(bytes, isUnsigned: true, isBigEndian: false);
        if (yValue >= P) return null;
        var xValue = RecoverX(yValue, sign);
        return xValue is { } found ? FromAffine(found, yValue) : null;
    }

    private static BigInteger? RecoverX(BigInteger yValue, bool sign)
    {
        var y2 = Mod(yValue * yValue);
        var u = Mod(y2 - 1);
        var v = Mod(D * y2 + 1);
        var x2 = Mod(u * Inverse(v));
        if (x2.IsZero) return sign ? null : BigInteger.Zero;
        var candidate = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (Mod(candidate * candidate - x2) != 0) candidate = Mod(candidate * SqrtMinusOne);
        if (Mod(candidate * candidate - x2) != 0) return null;
        if (!candidate.IsEven != sign) candidate = Mod(-candidate);
        return candidate;
    }

    private static EdPoint FromAffine(BigInteger? xValue, BigInteger yValue) => FromAffine(xValue!.Value, yValue);
}

/// <summary>
/// BoringSSL'in SPAKE2'si (crypto/curve25519/spake25519.cc), adb'nin kablosuz hata ayıklama eşleştirmesindeki
/// biçimiyle: istemci "alice", adlar sonlarındaki NUL ile birlikte, şifre = eşleştirme kodu + TLS'ten dışa
/// aktarılan 64 bayt. Sonuç 64 baytlık anahtar malzemesidir.
/// </summary>
internal sealed class Spake2
{
    internal static readonly byte[] ClientName = "adb pair client\0"u8.ToArray();
    internal static readonly byte[] ServerName = "adb pair server\0"u8.ToArray();

    /// <summary>"edwards25519 point generation seed (M)" ve "(N)" tohumlarından türetilmiş noktalar.</summary>
    private static readonly EdPoint M = EdPoint.Decode(Convert.FromHexString("5ada7e4bf6ddd9adb6626d32131c6b5c51a1e347a3478f53cfcf441b88eed12e"))!.Value;
    private static readonly EdPoint N = EdPoint.Decode(Convert.FromHexString("10e3df0ae37d8e7a99b5fe74b44672103dbddcbd06af680d71329a11693bc778"))!.Value;

    private readonly bool alice;
    private readonly byte[] myName, theirName;
    private readonly BigInteger privateKey;
    private readonly BigInteger passwordScalar;
    private readonly byte[] passwordHash;

    public byte[] Message { get; }

    /// <param name="random64">Test için sabit rastgelelik; verilmezse güvenli rastgele 64 bayt.</param>
    public Spake2(bool alice, byte[] password, byte[]? random64 = null)
    {
        this.alice = alice;
        myName = alice ? ClientName : ServerName;
        theirName = alice ? ServerName : ClientName;

        var random = random64 ?? RandomNumberGenerator.GetBytes(64);
        // x25519_sc_reduce, ardından eş çarpana (8) çarpılır.
        privateKey = Reduce(random) * 8;

        passwordHash = SHA512.HashData(password);
        var scalar = Reduce(passwordHash);
        // BoringSSL'in "password scalar hack"i: alt üç bit sıfır olacak biçimde l, 2l, 4l eklenir.
        if (!(scalar & 1).IsZero) scalar += EdPoint.L;
        if (!(scalar & 2).IsZero) scalar += 2 * EdPoint.L;
        if (!(scalar & 4).IsZero) scalar += 4 * EdPoint.L;
        passwordScalar = scalar;

        var mask = (alice ? M : N).Multiply(passwordScalar);
        Message = EdPoint.Base.Multiply(privateKey).Add(mask).Encode();
    }

    private static BigInteger Reduce(byte[] littleEndian) =>
        new BigInteger(littleEndian, isUnsigned: true, isBigEndian: false) % EdPoint.L;

    /// <summary>Karşı tarafın mesajından 64 baytlık anahtar malzemesi; nokta geçersizse null.</summary>
    public byte[]? Finish(ReadOnlySpan<byte> theirMessage)
    {
        if (EdPoint.Decode(theirMessage) is not { } theirs) return null;
        var unmasked = theirs.Add((alice ? N : M).Multiply(passwordScalar).Negate());
        var shared = unmasked.Multiply(privateKey).Encode();

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        void Update(ReadOnlySpan<byte> data)
        {
            Span<byte> length = stackalloc byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(length, (ulong)data.Length);
            sha.AppendData(length);
            sha.AppendData(data);
        }
        if (alice)
        {
            Update(myName);
            Update(theirName);
            Update(Message);
            Update(theirMessage);
        }
        else
        {
            Update(theirName);
            Update(myName);
            Update(theirMessage);
            Update(Message);
        }
        Update(shared);
        Update(passwordHash);
        return sha.GetHashAndReset();
    }
}

// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;

namespace CouchSubs.Core;

/// <summary>
/// AçıkAkış'ın kaynak kodunun adresi (AGPL-3.0 madde 6 ve 13: programı kullanan herkes kaynağa ulaşabilmeli).
/// windows/Directory.Build.props içindeki <c>AcikAkisRepo</c> değerinden gelir; çatal yapan kendi adresini yazar.
/// </summary>
public static class ProjectLinks
{
    /// <summary>Üzerine kurulan özgün proje.</summary>
    public const string Upstream = "https://github.com/yorulmazsinan/couchsubs";

    /// <summary>Bu sürümün deposu; yazılmadıysa null.</summary>
    public static string? Repository { get; } = typeof(ProjectLinks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "AcikAkisRepo")?.Value is { } value && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps ? url.ToString().TrimEnd('/') : null;
}

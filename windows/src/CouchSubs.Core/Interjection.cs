// SPDX-License-Identifier: AGPL-3.0-only

using System.Text;

namespace CouchSubs.Core;

/// <summary>
/// Yalnız ünlem ya da duygu sesinden oluşan altyazı satırı ("Hey!", "Oh.", "Uh...", "Mm-hmm.", "Oh, hey.", "Lucia: Hey!").
/// Böyle satır çeviri motoruna gitmez, oyun paketinde aranmaz; TV'de aslı gibi gösterilir (konuşan adı ayara göre korunur).
/// Motor "Hey!"i "Hey!", "Selam!", "Hey sen!" diye her seferinde başka çeviriyordu (#1576). Ünlemin yanında anlamlı söz varsa
/// ("Hey, wait up!", "Oh no, the cops!", "Ha! You missed.") satır normal çevrilir; "Yeah", "No", "Okay", "What?" gibi
/// anlamı olan sözcükler ünlem sayılmaz. Uzatılmış yazımlar ("Ohhh", "Hmmm", "Heyyy") ve gülme ("Hahaha") da ünlemdir.
/// Mac/iPhone (Interjection.swift) ve Android (Interjection.kt) aynı kurallar; ortak deneme dosyası interjections.json.
/// </summary>
public static class Interjection
{
    /// <summary>Ünlemler; karşılaştırma art arda yinelenen harfler teke indirilerek yapılır ("Ohhh" = "oh", "Mm-hmm" = "m-hm").</summary>
    internal static readonly HashSet<string> Words = new[]
    {
        "hey", "oh", "ooh", "ah", "aah", "uh", "um", "umm", "er", "erm", "hm", "hmm", "mm", "huh", "ugh", "whoa", "woah",
        "wow", "ow", "ouch", "sh", "shh", "psst", "aha", "oops", "whoops", "uh-huh", "mm-hmm", "mhm", "eh", "ha", "haha",
        "heh", "hehe", "phew", "yikes", "aw", "aww", "argh", "gah", "tsk", "hmph", "pfft",
    }.Select(Squeezed).ToHashSet();

    /// <summary>Ünlem satırının en çok sözcüğü ve uzunluğu: daha uzunu ünlem dizisi değil, okuma çöpüdür.</summary>
    internal const int MaxWords = 6;
    internal const int MaxLength = 60;

    /// <summary>Satır (konuşan adı ayrıldıktan sonra) yalnız ünlemlerden mi oluşuyor.</summary>
    public static bool IsOnly(string text)
    {
        var body = SpeakerPrefix.Parse(text)?.Body ?? text.Trim();
        if (body.Length == 0 || body.Length > MaxLength || body.Any(char.IsNumber)) return false;
        // Harf ve tire dışındaki her şey (noktalama, tırnak, kesme, üç nokta, uzun tire) ayraçtır.
        var spaced = new string(body.ToLowerInvariant().Select(c => char.IsLetter(c) || c == '-' ? c : ' ').ToArray());
        var tokens = spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim('-'))
            .Where(t => t.Length > 0).ToList();
        if (tokens.Count == 0 || tokens.Count > MaxWords) return false;
        return tokens.All(t => IsWord(Squeezed(t)));
    }

    private static bool IsWord(string token)
    {
        if (Words.Contains(token)) return true;
        // Gülme: "hahaha", "hehehe".
        return token.Length >= 4 && (IsRepeat(token, "ha") || IsRepeat(token, "he"));
    }

    private static bool IsRepeat(string token, string unit) =>
        token.Length % unit.Length == 0 && string.Concat(Enumerable.Repeat(unit, token.Length / unit.Length)) == token;

    /// <summary>Art arda yinelenen harfler teke iner ("ohhh" → "oh", "mm-hmm" → "m-hm").</summary>
    internal static string Squeezed(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text)
            if (result.Length == 0 || result[^1] != c) result.Append(c);
        return result.ToString();
    }
}

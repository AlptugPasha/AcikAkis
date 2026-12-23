// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Tuş ipucu sayılmış yazılar (<see cref="ButtonPrompts.IsPrompt"/>) hatırlanır; aynı ipucu tuş simgesi hiç okunmadan
/// yeniden belirince de altyazı gibi çevrilmez. Lies of P (#1576, beta.118): "✕ Investigate" ipucu kimi karede
/// "(8) Investigate" (ipucu sayılıp atılıyor), kimi karede simgesiz "Investigate" okunuyor ve çevriliyordu; ekipman
/// ekranının tuş çubuğu da simgeleri okunmayınca "Equip Unequip Switch Display", "Switch Display Rotate", "Equip Unequip L
/// Rotate Characte" diye çeviriye gidiyordu. Hatırlanan ipucunun sözcükleri (simge kalıntısı, düğme adı ve tek harf
/// dışında) aynen okunursa ("Investigate", "Open the door") ya da satırın en az iki sözcüğünün hepsi büyük harfle başlayıp
/// hatırlanan ipucu sözcüklerinden biriyse (kesik "Characte" ve bir harfi eksik "Equp" de sayılır) satır ipucudur. Cümle
/// sonu noktalaması, soru/ünlem, tırnak ve konuşan adı taşıyan satır ("Security guard: Open the door!") hiçbir zaman
/// ipucu sayılmaz. Hat sıfırlansa da unutulmaz (oyun aynı tuş çubuğunu her oturumda gösterir); en eskisi düşer.
/// Mac/iPhone (LearnedPrompts.swift) ve Android (LearnedPrompts.kt) aynı kuralları uygular; ortak deneme:
/// learned-prompts.json.
/// </summary>
public sealed class LearnedPrompts
{
    /// <summary>En çok bu kadar ipucu hatırlanır (en eskisi düşer).</summary>
    public const int MaxPhrases = 64;
    /// <summary>En çok bu kadar ipucu sözcüğü hatırlanır (en eskisi düşer).</summary>
    public const int MaxWords = 128;

    private readonly List<string> phrases = [];
    private readonly List<string> words = [];

    /// <summary>Son <see cref="Filter"/> çağrısında hatırlanan ipucunun okunuşu diye atılan satırlar (günlük için).</summary>
    public IReadOnlyList<string> Removed { get; private set; } = [];

    /// <summary>Son <see cref="Filter"/> çağrısında yalnız tuş çubuğu eyleminden oluştuğu için atılan satırlar (günlük
    /// için, #1774).</summary>
    public IReadOnlyList<string> RemovedActions { get; private set; } = [];

    /// <summary>
    /// Okumadan tuş ipuçlarını atar (<see cref="Reading.WithoutButtonPrompts"/> ile aynı: simgesi bulunmuş satır kalır),
    /// atılan ipuçlarını hatırlar ve hatırlanan ipucunun simgesiz okunuşunu da atar.
    /// </summary>
    public Reading Filter(Reading reading)
    {
        var removed = new List<string>();
        var actions = new List<string>();
        var kept = new List<TextLine>();
        var prompts = 0;
        foreach (var line in reading.Lines)
        {
            if (line.Icons is { Count: > 0 }) kept.Add(line);
            else if (ButtonPrompts.IsPrompt(line.Text)) { Learn(line.Text); prompts++; }
            else if (Knows(line.Text)) { removed.Add(line.Text); prompts++; }
            else if (IsBarActions(line.Text)) { actions.Add(line.Text); prompts++; }
            else kept.Add(line);
        }
        // Tuş çubuğunun üstünde kalan kesik sözcük ve simge kırıntısı ("vith", "engthen", "uip"; Elden Ring #1677) aynı
        // okumada ipucu atıldıysa altyazı değildir.
        if (prompts > 0) kept.RemoveAll(line => line.Icons is not { Count: > 0 } && IsCrumb(line.Text));
        Removed = removed;
        RemovedActions = actions;
        return kept.Count == reading.Lines.Count ? reading : new Reading(kept);
    }

    /// <summary>Satır ipucuysa hatırlar ve true döner; değilse hatırlanan ipucunun okunuşu mu (ortak deneme için).</summary>
    public bool Drops(string line)
    {
        if (ButtonPrompts.IsPrompt(line))
        {
            Learn(line);
            return true;
        }
        return Knows(line) || IsBarActions(line);
    }

    /// <summary>Tuş ipucu sayılmış satırın sözcüklerini hatırlar.</summary>
    public void Learn(string line)
    {
        var core = Words(line);
        if (core.Count is 0 or > 8) return;
        var key = string.Join(' ', core.Select(word => word.ToLowerInvariant()));
        phrases.Remove(key);
        phrases.Add(key);
        if (phrases.Count > MaxPhrases) phrases.RemoveAt(0);
        foreach (var word in core.Select(word => word.ToLowerInvariant()).Where(word => word.Length >= 3))
        {
            words.Remove(word);
            words.Add(word);
            if (words.Count > MaxWords) words.RemoveAt(0);
        }
    }

    /// <summary>Satır hatırlanan bir ipucunun simgesiz okunuşu mu.</summary>
    public bool Knows(string line)
    {
        if (phrases.Count == 0 || line.Any(c => "!?\"“”:".Contains(c)) || SubtitleStabilizer.EndsSentence(line)
            || SpeakerPrefix.Parse(line) is not null)
            return false;
        var core = Words(line);
        if (core.Count is 0 or > 8) return false;
        if (phrases.Contains(string.Join(' ', core.Select(word => word.ToLowerInvariant())))) return true;
        return core.Count >= 2 && core.All(word => char.IsUpper(word[0]) && IsKnownWord(word.ToLowerInvariant()));
    }

    /// <summary>
    /// Satır yalnız menü tuş çubuğu eylemlerinden mi oluşuyor (#1774, Lies of P envanteri: simgesi okunmayan "Equip",
    /// "Unequip", "Next", "Close", "O Select" hiçbir şey öğrenilmeden de altyazı sayılıyordu). Sözcükler (simge kalıntısı,
    /// düğme adı, tek harf dışında) yalnız harf, büyük harfle başlar ve <see cref="UiCommands.BarActions"/> eylemleridir.
    /// Cümle sonu, soru/ünlem, tırnak, iki nokta, konuşan adı ya da harf dışı karakter ("Next!", "Close the door.",
    /// "Next,") taşıyan satır sayılmaz.
    /// </summary>
    internal static bool IsBarActions(string line)
    {
        if (line.Any(c => "!?\"“”:".Contains(c)) || SubtitleStabilizer.EndsSentence(line) || SpeakerPrefix.Parse(line) is not null)
            return false;
        var core = new List<string>();
        foreach (var token in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (ButtonPrompts.IsButtonName(token) || ButtonPrompts.IsGlyphRemnant(token)) continue;
            if (token.Count(char.IsLetter) < 2) continue;
            if (!token.All(char.IsLetter) || !char.IsUpper(token[0])) return false;
            core.Add(token);
        }
        return core.Count is >= 1 and <= 4 && UiCommands.IsBarActions(core);
    }

    /// <summary>Hatırlanan ipucu sözcüğü mü: aynısı, kesik hali (en az beş harf: "characte") ya da bir harf farklısı
    /// (en az dört harf: "equp").</summary>
    private bool IsKnownWord(string word) =>
        words.Any(known => known == word
            || (word.Length >= 5 && known.StartsWith(word, StringComparison.Ordinal))
            || (word.Length >= 4 && known.Length >= 4 && OneEdit(word, known)));

    /// <summary>İki sözcük arasında en çok bir harf eklenmiş, silinmiş ya da değişmiş mi ("equp" / "equip").</summary>
    internal static bool OneEdit(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        if (a.Length > b.Length) (a, b) = (b, a);
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j])
            {
                i++;
                j++;
                continue;
            }
            if (++edits > 1) return false;
            if (a.Length == b.Length) i++;
            j++;
        }
        return edits + (b.Length - j) + (a.Length - i) <= 1;
    }

    /// <summary>Tek başına okunmuş kırıntı: tek sözcük, yalnız küçük harf, en çok sekiz harf ("vith", "engthen", "ip").</summary>
    internal static bool IsCrumb(string text)
    {
        var core = text.Trim();
        return core.Length is >= 1 and <= 8 && core.All(c => char.IsLetter(c) && char.IsLower(c));
    }

    /// <summary>İpucunun sözcükleri: tuş simgesi kalıntısı ("(8)", "X'"), düğme adı ("R3"), tek harf ve harfsiz parça
    /// dışındaki sözcüklerin harfleri ("Characte", "Investigate").</summary>
    internal static List<string> Words(string line)
    {
        var result = new List<string>();
        foreach (var token in ButtonPrompts.WithoutColonGlyphs(line).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (ButtonPrompts.IsButtonName(token) || ButtonPrompts.IsGlyphRemnant(token)) continue;
            var letters = new string(token.Where(char.IsLetter).ToArray());
            if (letters.Length < 2) continue;
            result.Add(letters);
        }
        return result;
    }

    /// <summary>Hatırlanan ipuçlarını unutur.</summary>
    public void Clear()
    {
        phrases.Clear();
        words.Clear();
        Removed = [];
        RemovedActions = [];
    }
}

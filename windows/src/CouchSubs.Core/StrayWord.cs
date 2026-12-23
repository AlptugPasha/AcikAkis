// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Ekran yazısının tek başına okunmuş 1-4 harflik anlamsız kırıntısı ("ORY)", "gund": PS5 ana ekranında oyun kapağının ve
/// simgelerin yazı sanılan parçaları, #1443) motora gitmez, yanına çizilmez. Kırıntı: tek sözcük, en çok dört harf, rakamsız,
/// sık İngilizce sözcük ("so", "OFF", "BACK", "MAP", "AMMO"), arayüz sözlüğündeki etiket ya da bilinen Türkçe sözcük değil.
/// Mac/iPhone (StrayWord.swift) ve Android (StrayWord.kt) aynı kurallar; ortak deneme dosyası turkish-menu.json.
/// </summary>
public static class StrayWord
{
    /// <summary>
    /// Kısa İngilizce sözcükler (oyun ve arayüz yazıları ağırlıklı); <see cref="ReadPlausibility.Common"/> ve sohbet
    /// kısaltmalarına ek. Listede olmayan gerçek bir kısa sözcük yalnız çevrilmeden kalır (aslı ekranda görünür).
    /// </summary>
    internal static readonly HashSet<string> English =
    [
        "a", "i", "x", "ok", "go", "up", "on", "off", "in", "out", "yes", "no", "map", "menu", "back", "exit",
        "quit", "save", "load", "play", "stop", "help", "info", "news", "mode", "edit", "view", "open", "drop",
        "bag", "bags", "item", "ammo", "gun", "guns", "shop", "bank", "cars", "mail", "mod", "mods", "skin", "gear",
        "kit", "hud", "xp", "hp", "mp", "lvl", "max", "min", "low", "high", "mid", "top", "easy", "hard", "auto",
        "aim", "fire", "jump", "walk", "swim", "ride", "fly", "dive", "sell", "pay", "paid", "cash", "card", "cost",
        "deal", "free", "full", "half", "list", "page", "prev", "skip", "tap", "push", "pull", "lock", "zoom", "pan",
        "turn", "road", "lane", "ramp", "park", "farm", "base", "camp", "fort", "port", "city", "zone", "area",
        "spot", "site", "land", "sea", "lake", "bay", "isle", "hill", "peak", "cave", "mine", "club", "bar", "pub",
        "cafe", "inn", "hall", "gym", "lab", "dock", "pier", "shed", "tent", "room", "wall", "roof", "bed", "desk",
        "box", "case", "loot", "raid", "race", "heal", "rest", "eat", "boss", "foe", "ally", "team", "gang", "clan",
        "duel", "win", "won", "lose", "lost", "tie", "rank", "tier", "star", "gold", "gem", "gems", "coin", "ore",
        "wood", "iron", "rock", "food", "meat", "fish", "herb", "oil", "gas", "fuel", "part", "tool", "axe", "bow",
        "shot", "bomb", "trap", "pack", "belt", "coat", "hat", "cap", "mask", "boot", "suit", "vest", "ring", "neck",
        "hair", "arm", "arms", "leg", "legs", "hand", "feet", "foot", "eyes", "ear", "nose", "lip", "mark", "pin",
        "flag", "goal", "task", "jobs", "copy", "cut", "undo", "redo", "send", "read", "sent", "text", "chat",
        "post", "feed", "less", "hide", "sort", "type", "size", "date", "week", "year", "age", "west", "east", "red",
        "blue", "pink", "gray", "grey", "tan", "teal", "cool", "hot", "cold", "warm", "dark", "slow", "fast", "near",
        "join", "host", "kick", "ban", "mute", "vote", "ping", "lag", "fps", "hdr", "tv", "pc", "ps", "app", "apps",
        "game", "user", "id", "pass", "code", "key", "keys", "via", "per", "vs", "etc", "sir", "miss", "hi", "ah",
        "uh", "um", "huh", "wow", "hey", "boom", "yay", "nay", "oops", "it", "is", "be", "by", "as", "at", "to",
        "do", "we", "he", "me", "my", "an", "or", "if", "of", "so", "us", "am", "add", "act", "ago", "air", "art",
        "ask", "ate", "bet", "bit", "bus", "buy", "cat", "cop", "cry", "cup", "die", "dig", "dry", "due", "egg",
        "end", "era", "fan", "fat", "fee", "fit", "fix", "fun", "fur", "gap", "hit", "ice", "ill", "ink", "jet",
        "joy", "kid", "lap", "law", "lay", "led", "lie", "log", "mad", "mix", "mud", "net", "nor", "nut", "odd",
        "pet", "pie", "pit", "pot", "raw", "rid", "rob", "rot", "row", "rub", "sad", "sat", "set", "sew", "shy",
        "sin", "sip", "sit", "six", "ski", "sky", "son", "spy", "sum", "sun", "tax", "tea", "ten", "tip", "toe",
        "toy", "two", "van", "war", "wet", "wig", "wit", "yet", "zip", "able", "acid", "aged", "also", "army",
        "away", "baby", "ball", "band", "bath", "bean", "bear", "beat", "beer", "bell", "bill", "bird", "bite",
        "blow", "boat", "body", "bone", "book", "born", "bowl", "burn", "busy", "cake", "calm", "came", "care",
        "cell", "chef", "chip", "clue", "cook", "corn", "crew", "crop", "cure", "dare", "dash", "data", "dawn",
        "dear", "debt", "deep", "deny", "diet", "dirt", "dish", "doll", "dose", "draw", "drew", "drug", "drum",
        "duck", "dull", "dust", "duty", "earn", "edge", "else", "evil", "exam", "fail", "fair", "fake", "fall",
        "fame", "fear", "file", "fill", "film", "firm", "flat", "flip", "flow", "folk", "fond", "fool", "form",
        "fuss", "gain", "gate", "gave", "gift", "glad", "glow", "glue", "grab", "grew", "grip", "grow", "gulf",
        "hack", "hang", "harm", "hate", "hawk", "heat", "heel", "hero", "hint", "hire", "hole", "holy", "hook",
        "horn", "hose", "hug", "hung", "hunt", "hurt", "idea", "inch", "jail", "jazz", "joke", "jury", "king",
        "kiss", "knee", "knew", "knot", "lack", "lady", "laid", "lamp", "lend", "lens", "liar", "lift", "lime",
        "line", "link", "lion", "loan", "loss", "loud", "luck", "lung", "main", "male", "mall", "mass", "meal",
        "melt", "memo", "mild", "milk", "mood", "moon", "nail", "navy", "neat", "nest", "note", "oath", "obey",
        "pain", "pair", "palm", "pile", "pine", "pipe", "plan", "plot", "plus", "poem", "poet", "pole", "poll",
        "pool", "poor", "pope", "pork", "pose", "pour", "pray", "pure", "rage", "rail", "rain", "rare", "rate",
        "rely", "rent", "rice", "rich", "risk", "role", "roll", "rope", "rose", "rude", "ruin", "rule", "rush",
        "safe", "sail", "salt", "sand", "seat", "seed", "seek", "self", "ship", "shoe", "sick", "sign", "silk",
        "sing", "sink", "slip", "snow", "soap", "sock", "soft", "soil", "sold", "sole", "song", "soon", "soul",
        "soup", "spin", "step", "stay", "suck", "tail", "tale", "tall", "tank", "tape", "tear", "tech", "term",
        "test", "tide", "tidy", "tile", "tiny", "tire", "toll", "tone", "tour", "tree", "trip", "tube", "tune",
        "twin", "unit", "vast", "vice", "wage", "wake", "wave", "weak", "wear", "wide", "wife", "wild", "wind",
        "wine", "wing", "wire", "wise", "wish", "wolf", "word", "wore", "yard", "zero",
    ];

    /// <summary>Parça tek başına okunmuş anlamsız kırıntı mı (yukarıdaki kurallar).</summary>
    public static bool IsStray(string text)
    {
        var plain = IconText.Plain(text).Trim();
        var words = ReadPlausibility.Words(plain);
        if (words.Count != 1) return false;
        var word = words[0];
        if (word.Any(char.IsDigit)) return false;
        var letters = new string(word.Where(char.IsLetter).ToArray());
        if (letters.Length is 0 or > 4) return false;
        var lower = letters.ToLowerInvariant();
        if (English.Contains(lower) || ReadPlausibility.Common.Contains(lower) || ReadPlausibility.Chat.Contains(lower)) return false;
        if (UiCommands.TranslateLabel(plain) is not null || ButtonIcons.IsButtonName(word)) return false;
        return !TurkishText.IsTurkishWord(word);
    }
}

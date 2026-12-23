// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Yazı tanımanın Latin harfin yerine okuduğu, görünüşü aynı Kiril ve Yunan harfler ("Мар" → "Map", "Cop: С'mon…" →
/// "Cop: C'mon…"). Mac/iPhone (LatinLookalikes.swift) ve Android (LatinLookalikes.kt) aynı tabloyu kullanır.
/// </summary>
public static class LatinLookalikes
{
    private static readonly Dictionary<char, char> Map = new()
    {
        ['А'] = 'A', ['В'] = 'B', ['Е'] = 'E', ['К'] = 'K', ['М'] = 'M', ['Н'] = 'H', ['О'] = 'O', ['Р'] = 'P', ['С'] = 'C',
        ['Т'] = 'T', ['Х'] = 'X', ['а'] = 'a', ['е'] = 'e', ['о'] = 'o', ['р'] = 'p', ['с'] = 'c', ['х'] = 'x', ['у'] = 'y',
        ['Α'] = 'A', ['Β'] = 'B', ['Ε'] = 'E', ['Ζ'] = 'Z', ['Η'] = 'H', ['Ι'] = 'I', ['Κ'] = 'K', ['Μ'] = 'M', ['Ν'] = 'N',
        ['Ο'] = 'O', ['Ρ'] = 'P', ['Τ'] = 'T', ['Υ'] = 'Y', ['Χ'] = 'X', ['ο'] = 'o',
    };

    /// <summary>Tablodaki her harf Latin karşılığıyla (menü etiketleri: bilinen İngilizce komut aranır, <see cref="UiCommands"/>).</summary>
    internal static string Latin(string text) => string.Concat(text.Select(c => Map.TryGetValue(c, out var latin) ? latin : c));

    /// <summary>
    /// Altyazı satırı: harflerinin çoğu Latinse (Latin olmayan her harfe en az dört Latin harf) görünüşü aynı Kiril/Yunan
    /// harfler Latin karşılığına çevrilir; Rusça ya da Yunanca altyazıya dokunulmaz. Kayıt (GTA 6): "Cop: С'mon, move it!"
    /// satırındaki Kiril С yüzünden satır çevrilmiyordu.
    /// </summary>
    public static string Fold(string text)
    {
        int latinLetters = 0, otherLetters = 0;
        foreach (var c in text)
        {
            if (!char.IsLetter(c)) continue;
            if (c < 0x250) latinLetters++; else otherLetters++;
        }
        return otherLetters > 0 && latinLetters >= 4 * otherLetters ? Latin(text) : text;
    }
}

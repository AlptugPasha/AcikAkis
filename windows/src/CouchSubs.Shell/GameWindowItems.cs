// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core;
using Region = (string Text, CouchSubs.Core.TextBox? Box, System.Collections.Generic.IReadOnlyList<CouchSubs.Core.ScreenTranslation.Item>? Blocks);

namespace CouchSubs.Shell;

/// <summary>
/// Oyun penceresinin üstündeki katman açıkken (#1479) ek alanların hangi kısmının orada kendi yerinde, hangisinin altyazı
/// penceresinde çizileceği. Yayın penceresiyle aynı ayrım (StreamWindow, Mac StreamWindowView): telefon (GTA 6 balonları ya da
/// "Ekranı çevir"in sohbet paneli) ve özgün stilli bloklar katmanda; stili bilinmeyen kutular altyazı penceresinde.
/// Kendiliğinden bulunan ekran yazıları (<paramref name="auto"/>) altyazı penceresinde hiç gösterilmez (beta.63), yalnız
/// katmanda.
/// </summary>
public static class GameWindowItems
{
    public const string PhoneId = "game-phone";

    /// <summary>Kendi yerinde çizilen öğe: özgün stilli, telefon kartının/panelinin parçası değil, boş değil.</summary>
    public static bool DrawsInPlace(ScreenTranslation.Item item) =>
        item.Look is not null && item.Panel is null && !ScreenPhoneCard.IsBackdrop(item) && item.Translation.Length > 0;

    public sealed record Parts(
        IReadOnlyList<ScreenTranslation.Item>? Phone,
        IReadOnlyList<ScreenTranslation.Item> InPlace,
        Dictionary<string, Region> Listed);

    public static Parts Split(IReadOnlyDictionary<string, Region> regions, IReadOnlyDictionary<string, Region> auto)
    {
        var all = new Dictionary<string, Region>(regions);
        foreach (var (id, region) in auto) all.TryAdd(id, region);
        var shown = ScreenRegions.Visible(all).ToList();
        IReadOnlyList<ScreenTranslation.Item>? messages = null, screenPanel = null;
        foreach (var (id, region) in shown)
        {
            if (region.Blocks is not { Count: > 0 } blocks) continue;
            if (id == PhoneId) messages = blocks;
            else if (ScreenPhoneCard.PanelOf(blocks) is not null) screenPanel = [.. blocks.Where(item => item.Panel is not null)];
        }
        var inPlace = ScreenTranslation.Layered(shown.Where(pair => pair.Key != PhoneId)
                                                     .SelectMany(pair => pair.Value.Blocks ?? []).Where(DrawsInPlace));
        var listed = new Dictionary<string, Region>();
        foreach (var (id, region) in shown)
        {
            if (!regions.ContainsKey(id)) continue;
            if (region.Blocks is not { Count: > 0 } blocks)
            {
                listed[id] = region;
                continue;
            }
            if (id == PhoneId) continue;
            var rest = blocks.Where(item => !DrawsInPlace(item) && item.Panel is null && !ScreenPhoneCard.IsBackdrop(item)).ToList();
            if (rest.Count > 0) listed[id] = (region.Text, region.Box, rest);
        }
        return new Parts(screenPanel ?? messages, inPlace, listed);
    }
}

// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Core;

/// <summary>
/// Ekranda zaten Türkçe olan satır (PS5'in Türkçe arayüzü): hedef dil Türkçeyken çevirmene gönderilmez (#289). Yazı
/// tanıma Türkçe harfleri bozduğu için ("Sistem Yazillml Güncellem€") çeviriden sonraki "aslıyla aynı" denetimi bu satırları
/// kaçırıyordu: motor bozuk harfleri düzeltip farklı bir metin döndürünce satır yeniden gösteriliyordu. Ölçüt temkinlidir:
/// Türkçe harf ve bilinen bir Türkçe sözcük birlikte bulunmalı; içinde Türkçe ad geçen İngilizce satır ("Atatürk said...")
/// çevrilir. Mac'teki CouchSubsCore/TurkishText.swift ve Android'deki TurkishText.kt ile aynı kurallar.
/// </summary>
public static partial class TurkishText
{
    /// <summary>Türkçe harfler (ü, ö, ç İngilizce satırda ancak yabancı adda geçer; tek başına yetmez).</summary>
    private const string Letters = "ğĞşŞıİüÜöÖçÇ";

    /// <summary>
    /// Havuz süzgecinin sözcüklerine ek, Türkçe arayüzde sık geçen ve İngilizcede olmayan sözcükler (katlanmış hâlleriyle
    /// karşılaştırılır; "sistem" yok: katlanınca İngilizce "system" ile bir harf farklı). Ardından oyunun kendi Türkçe
    /// altyazısında sık geçen konuşma sözcükleri (GitHub #337: "Yardımcı olabilir miyim, efendim?" çevrilmeye gidiyordu).
    /// </summary>
    internal static readonly string[] CommonWords = new[]
    {
        "daha", "sonra", "simdi", "degil", "haydi", "tamam", "evet", "hayir", "devam", "iptal", "giris", "guncelle",
        "guncellemesi", "yazilimi", "kurulum", "sirasinda", "sisteminizi", "sistemindeki", "kapatmayin", "baglanti",
        "baglantinizi", "uzaktan", "oynama", "dosyasi", "gostergesi", "kablosunu", "bir",
        "efendim", "yardimci", "olabilir", "miyim", "misin", "musun", "nasil", "neden", "burada", "tesekkurler", "merhaba",
        "gibi", "kadar", "belki", "hemen", "benim", "senin",
    }.Select(word => string.Concat(PoolFilter.Fold(word))).ToArray();

    /// <summary>
    /// PS5'in Türkçe ana ekranı ve oyun kartı menüsünün sözcükleri ("Öne Çıkan İpuçları", "Yakın zamanda oluşturulanlar",
    /// "Oyunlarınızdan 7 hikâye", "Resmi haberler"). Yazı tanıma Türkçe harfleri düz harfe çevirince ("Yakin zamanda olu...")
    /// satır İngilizce sanılıp paketle eşleşiyor ya da çevriliyordu (beta.89, Mac).
    /// </summary>
    internal static readonly string[] MenuWords = new[]
    {
        "yakin", "zamanda", "olusturulanlar", "ipuclari", "cikan", "ogrenin", "kullanmayi", "hikaye", "haberler",
        "oyunlarinizdan", "secenekler", "resmi", "yeni",
        // PS5'in Türkçe ana ekranı ve PlayStation Store'u (#1443, Windows beta.116): "Boş alan", "EN ÇOK SATANLAR", "Konsol
        // Depolama Alanı", "Yeni aylık oyunları keşfedin", "Son Oynananlar", "Pil Seviyesi", "Düzenini özelleştirme", "Yeni
        // pencere öğesi var", "Oyun Kataloğu", "İstek Listesi", "Yakın tarihli bir arkadaş etkinliği yok". İngilizce bir
        // sözcüğe bir harf yakın olanlar yok ("katalog" ~ "catalog", "planlar" ~ "planner").
        "bos", "cok", "satanlar", "konsol", "depolama", "alani", "aylik", "oyunlari", "kesfedin", "oynananlar", "seviyesi",
        "duzenini", "ozellestirme", "pencere", "ogesi", "katalogu", "istek", "liste", "listesi", "etkinlik", "etkinligi",
        "arkadas", "tarihli", "yok", "arka", "cevrimici", "icerikleri", "baglandi", "tanisma", "toplam", "saat", "pil",
        // PS5'in Türkçe ana ekranı, oyun kartı ve Uzaktan Oynama ayarları (#1576, Windows beta.117-120): "Tek Oyunculu",
        // "Kaldığınız yerden devam edin", "Mevcut etkinlik", "Etkinlik Ayrıntılarını Görüntüle", "Oyun Oyna", "Giriş
        // yapmadınız", "Cihazı Eşleştir", "Bağlantı Geçmişi", "Bağlantı Durumunu Gizle", "Kontrolün sizde olması için O
        // düğmesine basılı tutun", "DUALSHOCK 4 kablosuz kontrol cihazı bağlı", "Bu kontrol cihazını kim kullanıyor?",
        // "Grand Theft Auto serisinin en büyük, en sürükleyici açılımı geliyor", "Oyun Kütüphanesi", "Ebeveyn kontrolleri",
        // "Uygulama içi satın almalar içerir". "kontrol" yok: katlanınca İngilizce "control" ile bir harf farklı.
        "tek", "oyunculu", "kaldiginiz", "yerden", "mevcut", "ayrintilarini", "goruntule", "oyna", "yapmadiniz", "cihazi",
        "eslestir", "gecmisi", "durumunu", "gizle", "kontrolun", "dugmesine", "basili", "tutun", "kablosuz", "bagli",
        "kullaniyor", "kullanarak", "serisinin", "buyuk", "surukleyici", "geliyor", "kutuphanesi", "ebeveyn", "boyut",
        "uygulama", "almalar", "icerir", "yalnizca",
    }.Select(word => string.Concat(PoolFilter.Fold(word))).ToArray();

    /// <summary>
    /// PS5'in oyun sırasında da köşede çıkan Türkçe bildirimlerinin sözcükleri ("…, Uzaktan Oynama'yı kullanarak bağlandı.",
    /// "Kupa kazanıldı!", "Kulaklık bağlantısı kesildi.", "Kontrol cihazı pil seviyesi düşük.", "Oturum Açtı", "dinlenme
    /// moduna girecek", "Yakın başarı", "… bölümüne eklendi."). Bu satırlar oyunun ekranında da göründüğü için konsol
    /// arayüzünün işareti sayılmaz (<see cref="ConsoleLines"/>).
    /// </summary>
    internal static readonly string[] NoticeWords = new[]
    {
        "baglandi", "kazanildi", "kesildi", "eklendi", "girecek", "dusuk", "acti", "kapatti", "basari",
    }.Select(word => string.Concat(PoolFilter.Fold(word))).ToArray();

    /// <summary>
    /// İngilizcede de sözcük ya da ad olan Türkçe arayüz sözcükleri ("Son Oynananlar", "Boş alan", "Yeni pencere öğesi var"):
    /// satırda ancak başka bir Türkçe sözcükle birlikte sayılır ("Alan's son" İngilizcedir).
    /// </summary>
    internal static readonly string[] WeakWords = new[] { "son", "alan", "var" }
        .Select(word => string.Concat(PoolFilter.Fold(word))).ToArray();

    private static readonly string[] Known = [.. PoolFilter.TurkishWords, .. CommonWords, .. MenuWords];

    /// <summary>
    /// Türkçe çoğul ve iyelik ekleri (sözcük sonu, harfler düzleşmiş): "Kupalar", "Oyunları" ("oyunlarl": ı → l okunmuş),
    /// "Haberleri", "sisteminiz", "yükleniyor". -lar/-ler yalnız Türkçede sık ünsüz ya da "a"dan sonra sayılır: İngilizce
    /// "Popular", "Similar", "Dollar", "Solar", "Controller", "Butler", "Templar" Türkçe sayılmaz.
    /// </summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"(?:[arnmsktyzdc]lar|[rnmsk]ler|l[ae]r[il]|l[ae]r[il]n|iyor|iniz|inizi|imiz)$")]
    private static partial System.Text.RegularExpressions.Regex Suffix();

    /// <summary>Satır yüksek güvenle Türkçe mi: en az bir Türkçe harf ve en az bir bilinen Türkçe sözcük.</summary>
    public static bool IsSure(string text)
    {
        if (!text.Any(c => Letters.Contains(c))) return false;
        return PoolFilter.Fold(text).Any(word => Known.Any(known => PoolFilter.IsClose(word, known)));
    }

    /// <summary>
    /// Türkçe harfleri yazı tanımada düz harfe dönmüş Türkçe satır mı ("Yakin zamanda olu...", "Bos alan", "EN COK
    /// SATANLAR", "Konsol Depolama Alani", "Yeni ayllk oyunlarl kesfedin"): bilinen Türkçe sözcükler ya da Türkçe ekli
    /// sözcükler (<see cref="Suffix"/>) iki ve daha çok harfli sözcüklerin en az yarısı, en az ikisi ve en az biri
    /// İngilizcede olmayan sözcük. Tek sözcüklü satır ("Kupalar", "Haberler") en az beş harfli ve İngilizcede olmayan bilinen
    /// ya da ekli sözcükse Türkçedir. İçinde tek Türkçe sözcük geçen İngilizce satır çevrilir.
    /// </summary>
    public static bool IsFolded(string text)
    {
        var folded = PoolFilter.Fold(text);
        var plain = PlainWords(text);
        int strong = 0, weak = 0, words = 0;
        string? only = null;
        for (var i = 0; i < folded.Count; i++)
        {
            var word = folded[i];
            if (word.Length < 2 || !word.Any(char.IsLetter)) continue;
            words++;
            only = word;
            if (WeakWords.Contains(word)) weak++;
            else if (Known.Any(known => PoolFilter.IsClose(word, known))
                     || (i < plain.Count && plain[i].Length >= 6 && Suffix().IsMatch(plain[i]))) strong++;
        }
        var hits = strong + weak;
        if (words == 1) return strong == 1 && only!.Length >= 5;
        return strong >= 1 && hits >= 2 && hits * 2 >= words;
    }

    /// <summary>
    /// <see cref="PoolFilter.Fold"/> ile aynı sözcükler, harf eşlemesi olmadan (küçük harf, işaretsiz, ı → i): ek denetimi
    /// gerçek "l" harfine bakar ("Premier", "Carrier" katlanınca "-ier" olur, Türkçe sayılmamalı).
    /// </summary>
    private static List<string> PlainWords(string text)
    {
        var plain = text.Replace('İ', 'i').ToLowerInvariant().Replace('ı', 'i').Normalize(System.Text.NormalizationForm.FormD);
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (var c in plain)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) word.Append(c);
            else if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
        }
        if (word.Length > 0) words.Add(word.ToString());
        return words;
    }

    /// <summary>
    /// Çeviri aslıyla aynı mı (ad, sayı, zaten Türkçe yazı): iki yan Türkçe harfleri düzleştirilip (ç → c, ğ → g, ı/İ → i,
    /// ö → o, ş → s, ü → u), büyük/küçük harf ve yazı tanımanın l/ı karışıklığı gözetilmeden karşılaştırılır. Yazı tanımanın
    /// düzleştirdiği "Bos alan"ı motor "Boş alan" diye döndürünce aynı yazı yanına yeniden çiziliyordu (#1443).
    /// </summary>
    public static bool IsUnchanged(string source, string translation) =>
        TextMatch.IsSimilar(string.Join(' ', PoolFilter.Fold(source)), string.Join(' ', PoolFilter.Fold(translation)), 0.90);

    /// <summary>Tek sözcük bilinen bir Türkçe sözcük mü (harfleri düzleşmiş de olsa: "Bos", "cok", "yok").</summary>
    public static bool IsTurkishWord(string text) =>
        PoolFilter.Fold(text) is [var word] && (WeakWords.Contains(word) || Known.Any(known => PoolFilter.IsClose(word, known)));

    /// <summary>Satır Türkçe mi (<see cref="IsSure"/> ya da <see cref="IsFolded"/>).</summary>
    public static bool LooksTurkish(string text) => IsSure(text) || IsFolded(text);

    /// <summary>
    /// Satır PS5'in oyun sırasında da çıkan bildirimi mi (<see cref="NoticeWords"/>): "Uzaktan Oynama'yı kullanarak
    /// bağlandı.", "Kupa kazanıldı!".
    /// </summary>
    public static bool IsConsoleNotice(string text) =>
        PoolFilter.Fold(text).Any(word => NoticeWords.Any(notice => PoolFilter.IsClose(word, notice)));

    /// <summary>Ekranda en az bu kadar konsol arayüzü satırı (<see cref="ConsoleLines"/>) varsa ekran konsolun Türkçe arayüzüdür.</summary>
    public const int ConsoleScreenLines = 2;

    /// <summary>
    /// Okumanın konsolun Türkçe arayüzünden satırları: Türkçe (<see cref="LooksTurkish"/>) ve oyun sırasında da çıkan
    /// bildirim olmayan paragraflar (#1576). PS5'in Türkçe ana ekranında ("Oyunlar", "Medya içerikleri", "Tek Oyunculu",
    /// "Kaldığınız yerden devam edin") oyun kartlarının İngilizce logoları ("BLACK", "WUKONG", "share factory", "PLAYROOM")
    /// Türkçe satırların arasında okunup çevriliyor, ikiz kutuları ana ekranın öğelerini örtüyordu.
    /// </summary>
    public static int ConsoleLines(IEnumerable<string> paragraphs) =>
        paragraphs.Count(paragraph => LooksTurkish(paragraph) && !IsConsoleNotice(paragraph));
}

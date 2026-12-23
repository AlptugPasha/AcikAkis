# AçıkAkış

Windows için özgür bir uygulama: PS5'inizi Uzaktan Oynatma ile bilgisayarda oynatır ve İngilizce altyazıları anında Türkçeye
çevirir.

> Resmî olmayan, bağımsız bir projedir. Sony Interactive Entertainment ile bağlantısı yoktur, onun tarafından onaylanmamıştır.
> "PlayStation", "PS5" ve "DualSense", Sony Interactive Entertainment Inc.'in markalarıdır.

## İki uygulama, tek pencere

AçıkAkış iki açık kaynak projeyi **tek uygulamada birleştirir**:

- **chiaki-ng**: PS5'e bağlanıp görüntüyü, sesi ve kolu taşıyan Uzaktan Oynatma çekirdeği
- **CouchSubs**: ekrandaki altyazıyı okuyup çeviren bölüm ve arayüz

CouchSubs'ı ve chiaki-ng'yi **ayrı ayrı kurmanız, aynı anda açmanız ya da birbirine bağlamanız gerekmez**; ikisi de paketin
içindedir. Oyun görüntüsü, AçıkAkış için yazılan **DirectX 11 (D3D11)** oynatıcıyla çizilir: ekran kartında çözülür, büyütülür
ve gösterilir.

## Neler yapar

- PS5 görüntüsü, sesi ve kolu tek pencerede (1080p60'a kadar; H.264/H.265; donanımla çözme; kenarsız tam ekran)
- NVIDIA RTX Video Super Resolution, Intel VSR ya da Lanczos ile büyütme ve keskinleştirme
- Ekrandaki İngilizce altyazıyı okur, Türkçesini oyun penceresinin altında gösterir
- Ücretsiz çevrimdışı çeviri ya da kendi anahtarınızla Gemini, DeepL, OpenAI, Claude, DeepSeek
- Reklam, hesap ve kullanım verisi toplama yok ([Gizlilik](PRIVACY.md))

Uygulamayla **oyun, oyun metni, oyun görseli ya da hazır oyun çevirisi verilmez**. PS5'iniz, oyununuz ve PlayStation hesabınız
sizin olmalıdır. Uygulama hiçbir kopya korumasını aşmaz; kendi konsolunuza bağlanır. Sony'nin resmî istemcisi olmadığından
kullanımı PlayStation koşullarına uymayabilir; sorumluluk kullanıcınındır.

## Kurulum

1. **Releases** bölümündeki zip dosyasını indirip bir klasöre açın.
2. Ücretsiz çevrimdışı çeviri için `ct2-kur.ps1` dosyasına sağ tıklayıp *PowerShell ile çalıştır* deyin. (python.org ve PyPI'den
   resmî dosyaları indirir. [Visual C++ Redistributable x64](https://aka.ms/vs/17/release/vc_redist.x64.exe) gerekir.)
   Yalnız çevrimiçi çeviri kullanacaksanız bu adım gerekmez.
3. `AcikAkis.exe`'yi açın.

Windows 10 (19041) ya da 11, 64 bit gerekir.

## Kaynaktan derleme

Gerekenler: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) ve [MSYS2](https://www.msys2.org).

```sh
# MSYS2 UCRT64 kabuğunda: FFmpeg'i indirip derler, sonra couchsubs_native.dll'i üretir
./araclar/yerel-derle.sh
```

```powershell
# PowerShell'de: uygulamayı dagitim\AcikAkis klasörüne çıkarır
.\araclar\dagit.ps1
```

Xbox bölümü isteğe bağlıdır; Node.js ile `windows/xbox-bridge` içinde `npm ci` ve `npm run build` çalıştırılırsa pakete girer.

## Lisans

GNU AGPL-3.0 ([LICENSE](LICENSE)). AçıkAkış, Sinan Yorulmaz'ın [CouchSubs](https://github.com/yorulmazsinan/couchsubs)
projesinin **değiştirilmiş sürümüdür** (Copyright (C) 2026 Sinan Yorulmaz) ve
[chiaki-ng](https://github.com/chiaki-ng/chiaki-ng) kodunun değiştirilmiş bir kopyasını içerir. İkisinin de geliştiricilerine
teşekkürler; AçıkAkış onların ürünü değildir, sorunları onlara bildirmeyin. Yapılan değişiklikler: [NOTICE](NOTICE). Diğer
bileşenler: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) ve [licenses](licenses).

Çatal yaparsanız ya da değiştirip dağıtırsanız: bu bildirimleri koruyun, değiştirdiğinizi ve tarihini yazın, kaynağı aynı
lisansla verin ve `windows/Directory.Build.props` içindeki `AcikAkisRepo` değerine kendi adresinizi yazın.

Yazılım **hiçbir garanti verilmeden**, olduğu gibi sunulur.

## English

AçıkAkış is a free Windows app that plays your own PS5 over Remote Play and translates on-screen English subtitles into Turkish
in real time. It combines CouchSubs and chiaki-ng in a single app, so you do not need to install either one separately, and
renders the game with its own DirectX 11 (D3D11) player. It is an unofficial, modified version of CouchSubs (Copyright (C) 2026 Sinan Yorulmaz) and contains a modified
copy of chiaki-ng. Licensed under the GNU AGPL-3.0, without any warranty. Not affiliated with or endorsed by Sony Interactive
Entertainment, CouchSubs or chiaki-ng. No games, game text, artwork or translation packs are included.

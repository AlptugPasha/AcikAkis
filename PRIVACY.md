# Gizlilik

*Son güncelleme: 2026-12-23*

AçıkAkış'ın sunucusu yoktur. Hesap istemez, reklam göstermez, kullanım verisi ya da çökme raporu göndermez. Okunan altyazılar
geliştiriciye ya da ortak bir havuza **gönderilmez**.

**Bilgisayarda kalanlar** (`%LOCALAPPDATA%\AcikAkis`)

- Oyun görüntüsü yalnız altyazıyı okumak için bellekte işlenir, kaydedilmez.
- PlayStation Network hesap kimliği, PS5 eşleme anahtarı ve girdiğiniz çeviri anahtarları, yalnız Windows kullanıcı
  hesabınızın açabileceği şifreli bir dosyada (DPAPI) saklanır.
- Altyazı geçmişi, ayarlar ve günlükler bu klasördedir. "Günlüğü Kopyala" yalnız panoya ya da dosyaya kopyalar. Günlüğü
  biriyle paylaşmadan önce içine bakın: cihaz adı, yerel adresler ve okunan oyun yazıları bulunabilir.

**Dışarıyla kurulan bağlantılar**

- **PS5 / Xbox / TV:** ev ağınızdaki cihazlarınızla.
- **Sony ya da Microsoft:** giriş yaparsanız kendi sayfalarında. AçıkAkış şifrenizi görmez.
- **Hugging Face, NVIDIA:** çeviri modeli, gelişmiş yazı tanıma modeli ve (seçerseniz) CUDA dosyaları indirilir.
- **Çevrimiçi çeviri (yalnız siz seçerseniz):** okunan İngilizce satırlar ve bağlam için son birkaç satır, kendi anahtarınızla
  seçtiğiniz hizmete (Gemini, DeepL, OpenAI, Claude, DeepSeek) gider. O hizmetin gizlilik koşulları geçerlidir.
- **Başka cihazda göster:** altyazı ev ağınızda, erişim anahtarlı bir adresten sunulur.

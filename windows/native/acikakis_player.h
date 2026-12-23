/* SPDX-License-Identifier: AGPL-3.0-only */
/* AçıkAkış oyun penceresi: PS5 görüntüsünü bu bilgisayarda oynanabilir hale getirir.
 *  - Görüntü: FFmpeg D3D11VA donanım çözme (H.264 / H.265) -> D3D11 VideoProcessor -> DXGI flip swapchain.
 *    Donanım çözme açılamazsa yazılım çözme + D3D11 dokuya yükleme (yine D3D11 ile sunulur).
 *  - Ölçekleme: NVIDIA RTX Video Super Resolution (VideoProcessor akış uzantısı), Intel VSR; desteklenmezse
 *    Lanczos + keskinleştirme gölgelendiricisi.
 *  - Ses: Opus (libchiaki) -> WASAPI paylaşımlı mod.
 *  - Kol: SDL2 GameController (DualSense, DualShock 4, XInput); titreşim, tetik efektleri, ışık çubuğu, hareket ve dokunmatik yüzey.
 *  - Pencere: kenarlı / kenarsız tam ekran (F11, Alt+Enter, çift tıklama).
 * couchsubs_native.c bu nesneyi oturuma bağlar; C# tarafı yalnız couchsubs_native.h'deki işlevleri çağırır. */
#ifndef ACIKAKIS_PLAYER_H
#define ACIKAKIS_PLAYER_H

#include <stddef.h>
#include <stdint.h>
#include <stdbool.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct aa_player aa_player;

/* Ölçekleme kipleri. */
enum {
    AA_UPSCALE_OFF = 0,     /* çift doğrusal (yalnız VideoProcessor) */
    AA_UPSCALE_AUTO = 1,    /* RTX/Intel VSR varsa o, yoksa Lanczos */
    AA_UPSCALE_VSR = 2,     /* yalnız VSR (yoksa çift doğrusal) */
    AA_UPSCALE_LANCZOS = 3  /* Lanczos + keskinleştirme gölgelendiricisi */
};

/* Oyuncu olayları (pencere kapandı, durum metni değişti). */
enum {
    AA_PLAYER_EVENT_CLOSED = 1,       /* kullanıcı oyun penceresini kapattı */
    AA_PLAYER_EVENT_STATUS = 2,       /* text: kısa durum (çözücü, ölçekleyici) */
    AA_PLAYER_EVENT_CONTROLLER = 3,   /* text: bağlı kolların adları ("" yoksa) */
    AA_PLAYER_EVENT_FULLSCREEN = 4    /* value: 1 tam ekran, 0 pencere */
};

typedef void (*aa_player_event_cb)(int event, int value, const char *text, void *user);
typedef void (*aa_player_log_cb)(int level, const char *message, void *user);
/* Okuma (OCR) için BGRA kare; bellek yalnız çağrı süresince geçerlidir. */
typedef void (*aa_player_frame_cb)(const uint8_t *bgra, int width, int height, int stride, void *user);

typedef struct {
    int upscale;          /* AA_UPSCALE_* */
    int sharpness;        /* 0..100, Lanczos keskinleştirme */
    int fullscreen;       /* 1: kenarsız tam ekran açılır */
    int vsync;            /* 1: dikey eşitleme (önerilir) */
    int audio;            /* 1: ses bu bilgisayarda çalınır */
    int volume;           /* 0..100 */
    int controller;       /* 1: kol girdisi PS5'e gönderilir */
    int keyboard;         /* 1: klavye kolu taklit eder */
    int hw_decode;        /* 1: D3D11VA donanım çözme (varsayılan); 0 yazılım */
    int show_stats;       /* 1: pencere başlığında anlık istatistik */
    int window_x, window_y, window_w, window_h; /* 0 ise varsayılan */
} aa_player_config;

aa_player *aa_player_create(const aa_player_config *config, aa_player_event_cb event, aa_player_log_cb log, void *user);
void aa_player_destroy(aa_player *player);
void aa_player_set_config(aa_player *player, const aa_player_config *config);
void aa_player_set_fullscreen(aa_player *player, int fullscreen);
void aa_player_show(aa_player *player, int show);
void aa_player_set_title(aa_player *player, const char *utf8_title);

/* --- Oturum tarafı (couchsubs_native.c) --- */

/* Yeni akış başlarken: codec 0 H.264, 1 H.265. Çözücü yeniden kurulur. */
int aa_player_begin_stream(aa_player *player, int codec, int width, int height, int fps, int bitrate_kbps);
void aa_player_end_stream(aa_player *player);
/* Bir Annex-B örneği. Dönüş: <0 çözücü hatası (libchiaki yeni anahtar kare ister), 0 başarı. */
int aa_player_video_sample(aa_player *player, const uint8_t *buf, size_t size);
/* Okuma karesi: en çok max_fps kez frame() çağrılır. */
void aa_player_set_frame_sink(aa_player *player, aa_player_frame_cb frame, void *user, int max_fps);

/* Ses (Opus çözülmüş PCM, 16 bit). */
void aa_player_audio_format(aa_player *player, uint32_t channels, uint32_t rate);
void aa_player_audio_frame(aa_player *player, const int16_t *buf, size_t samples_per_channel);

/* Kol: oturuma gönderen işlev; session NULL ise gönderilmez. */
struct chiaki_session_t;
void aa_player_attach_session(aa_player *player, struct chiaki_session_t *session);
void aa_player_rumble(aa_player *player, uint8_t left, uint8_t right);
void aa_player_trigger_effects(aa_player *player, uint8_t type_left, const uint8_t *left, uint8_t type_right, const uint8_t *right);
void aa_player_led(aa_player *player, uint8_t r, uint8_t g, uint8_t b);
void aa_player_player_index(aa_player *player, uint8_t index);
void aa_player_motion_reset(aa_player *player);

/* Yalnız testler: bir sonraki çizimde pencere içeriğini 32 bit BMP olarak yazar. */
void aa_player_debug_snapshot(aa_player *player, const char *path);
/* Yalnız testler: geçerli ölçekleyici (0 çift doğrusal, 1 RTX VSR, 2 Intel VSR, 3 Lanczos) ve çözücü (1 D3D11VA, 2 yazılım). */
int aa_player_debug_scaler(aa_player *player);
int aa_player_debug_decoder(aa_player *player);
/* Yalnız testler: aynı turda gelen hızlı basış PS5'e gidiyor mu (1 evet, 0 kayboldu, -1 kol iş parçacığı yok). */
int aa_player_debug_quick_tap(aa_player *player, int trigger);
/* Yalnız testler: kol gecikmesi ölçüsü (varış zamanı, kol saati; ns). En büyük gecikme (ms). */
int aa_player_debug_lag_meter(const uint64_t *host_ns, const uint64_t *device_ns, int count);

#ifdef __cplusplus
}
#endif

#endif

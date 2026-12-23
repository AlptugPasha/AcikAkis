/* SPDX-License-Identifier: AGPL-3.0-only */
/* AçıkAkış oyun penceresi testi (PS5'siz): bir Annex-B dosyasını PS5 akışı gibi oyun penceresine verir, ekran ve okuma
 * karelerini BMP olarak yazar, kullanılan çözücü ve ölçekleyiciyi bildirir.
 *   acikakis_player_test <dosya> <h264|hevc> <upscale 0-3> <çıkış klasörü> [pencere genişliği yüksekliği] [hw 0|1] [fs]
 * 9. değer keskinlik (0-100, varsayılan 50; 8. değer "-" verilebilir).
 * "fs": 120. karede kenarsız tam ekrana geçer, pencerenin monitörü kenarlıksız kapladığını denetler, 300. karede geri döner. */
#include "acikakis_player.h"

#include <libavcodec/avcodec.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <windows.h>

static int ocr_frames = 0;

/* Oyun penceresinin şimdiki durumu: kenarlıksız mı, monitörü tam kaplıyor mu. */
static int check_fullscreen(int want, RECT *before)
{
	HWND hwnd = FindWindowW(L"AcikAkisOyunPenceresi", NULL);
	if(!hwnd)
	{
		printf("TAM EKRAN: pencere bulunamadı\n");
		return 0;
	}
	RECT r;
	GetWindowRect(hwnd, &r);
	MONITORINFO mi = { sizeof(mi) };
	GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), &mi);
	LONG style = GetWindowLongW(hwnd, GWL_STYLE);
	int covers = r.left == mi.rcMonitor.left && r.top == mi.rcMonitor.top && r.right == mi.rcMonitor.right && r.bottom == mi.rcMonitor.bottom;
	int borderless = (style & WS_CAPTION) == 0 && (style & WS_THICKFRAME) == 0;
	printf("TAM EKRAN %s: pencere %ld,%ld-%ld,%ld monitör %ld,%ld-%ld,%ld kenarlıksız=%d kaplıyor=%d\n", want ? "açık" : "kapalı",
			r.left, r.top, r.right, r.bottom, mi.rcMonitor.left, mi.rcMonitor.top, mi.rcMonitor.right, mi.rcMonitor.bottom, borderless, covers);
	if(want)
		return covers && borderless;
	int restored = before && r.left == before->left && r.top == before->top && r.right == before->right && r.bottom == before->bottom;
	printf("TAM EKRAN geri: eski yerine döndü=%d çerçeveli=%d\n", restored, !borderless);
	return restored && !borderless;
}
static char out_dir[512];

static void on_log(int level, const char *message, void *user)
{
	(void)user;
	printf("[%d] %s\n", level, message);
	fflush(stdout);
}

static void on_event(int ev, int value, const char *text, void *user)
{
	(void)user;
	printf("olay %d (%d): %s\n", ev, value, text ? text : "");
	fflush(stdout);
}

static void on_frame(const uint8_t *bgra, int w, int h, int stride, void *user)
{
	(void)user;
	ocr_frames++;
	if(ocr_frames != 10)
		return;
	char path[600];
	snprintf(path, sizeof(path), "%s/okuma.bmp", out_dir);
	FILE *fp = fopen(path, "wb");
	if(!fp)
		return;
	BITMAPFILEHEADER fh = { 0 };
	BITMAPINFOHEADER ih = { 0 };
	ih.biSize = sizeof(ih);
	ih.biWidth = w;
	ih.biHeight = -h;
	ih.biPlanes = 1;
	ih.biBitCount = 32;
	fh.bfType = 0x4D42;
	fh.bfOffBits = sizeof(fh) + sizeof(ih);
	fh.bfSize = fh.bfOffBits + (DWORD)(w * 4 * h);
	fwrite(&fh, sizeof(fh), 1, fp);
	fwrite(&ih, sizeof(ih), 1, fp);
	for(int y = 0; y < h; y++)
		fwrite(bgra + (size_t)y * (size_t)stride, 1, (size_t)w * 4, fp);
	fclose(fp);
	printf("okuma karesi %dx%d yazıldı\n", w, h);
}

/* Kol gecikmesi ölçüsü. Kol 4 ms'de bir rapor gönderir; 60 sn, saati bilgisayarınkinden 100 ppm hızlı. Birinci durumda
 * rapor hep 7 ms'de gelir (ölçü küçük kalmalı); ikincide 20. ile 22. saniye arası Bluetooth raporları bekletir ve
 * hepsini 22. saniyede toplu verir (kullanıcının videosundaki 2,2 sn takılma): ölçü yaklaşık 2000 ms olmalı. */
static void lag_meter_check(void)
{
	enum { N = 15000 };
	static uint64_t host[N], dev[N];
	int results[2];
	for(int burst = 0; burst < 2; burst++)
	{
		for(int i = 0; i < N; i++)
		{
			uint64_t d = (uint64_t)i * 4000000ull;
			dev[i] = 5000000000ull + d + d / 10000; /* 100 ppm */
			uint64_t arrive = d + 7000000ull;
			if(burst && d >= 20000000000ull && d < 22000000000ull)
				arrive = 22000000000ull + 7000000ull + (uint64_t)i * 1000ull;
			host[i] = 1000000000ull + arrive;
		}
		results[burst] = aa_player_debug_lag_meter(host, dev, N);
	}
	int ok = results[0] < 20 && results[1] > 1900 && results[1] < 2100;
	printf("SONUÇ KOL GECİKME ÖLÇÜSÜ: düzgün %d ms, 2 sn birikme %d ms: %s\n", results[0], results[1], ok ? "GEÇTİ" : "HATALI");
}

int main(int argc, char **argv)
{
	lag_meter_check();
	if(argc < 5)
	{
		fprintf(stderr, "kullanım: %s <dosya> <h264|hevc> <upscale> <çıkış> [w h] [hw]\n", argv[0]);
		return 2;
	}
	int hevc = strcmp(argv[2], "hevc") == 0;
	int upscale = atoi(argv[3]);
	snprintf(out_dir, sizeof(out_dir), "%s", argv[4]);
	int win_w = argc > 6 ? atoi(argv[5]) : 1920;
	int win_h = argc > 6 ? atoi(argv[6]) : 1080;
	int hw = argc > 7 ? atoi(argv[7]) : 1;
	int fs_test = argc > 8 && strcmp(argv[8], "fs") == 0;
	int sharpness = argc > 9 ? atoi(argv[9]) : 50;
	int fs_ok = 1;
	RECT windowed = { 0 };

	FILE *fp = fopen(argv[1], "rb");
	if(!fp)
		return 3;
	fseek(fp, 0, SEEK_END);
	long size = ftell(fp);
	fseek(fp, 0, SEEK_SET);
	uint8_t *data = malloc((size_t)size + AV_INPUT_BUFFER_PADDING_SIZE);
	fread(data, 1, (size_t)size, fp);
	memset(data + size, 0, AV_INPUT_BUFFER_PADDING_SIZE);
	fclose(fp);

	aa_player_config cfg;
	memset(&cfg, 0, sizeof(cfg));
	cfg.upscale = upscale;
	cfg.sharpness = sharpness;
	cfg.vsync = 1;
	cfg.audio = 0;
	cfg.volume = 100;
	cfg.controller = 1;
	cfg.hw_decode = hw;
	cfg.show_stats = 1;
	cfg.window_w = win_w;
	cfg.window_h = win_h;
	cfg.window_x = 40;
	cfg.window_y = 40;
	aa_player *player = aa_player_create(&cfg, on_event, on_log, NULL);
	if(!player)
	{
		printf("SONUÇ: oyun penceresi açılamadı\n");
		return 4;
	}
	aa_player_show(player, 1);
	{
		int tap = aa_player_debug_quick_tap(player, 0);
		int trig = aa_player_debug_quick_tap(player, 1);
		printf("SONUÇ KOL: hızlı X basışı %s, hızlı R2 %s\n", tap == 1 ? "GEÇTİ" : tap == 0 ? "KAYBOLDU" : "SINANAMADI",
				trig == 1 ? "GEÇTİ" : trig == 0 ? "KAYBOLDU" : "SINANAMADI");
	}
	if(aa_player_begin_stream(player, hevc, 1280, 720, 60, 10000) != 0)
	{
		printf("SONUÇ: çözücü açılamadı\n");
		return 5;
	}
	aa_player_set_frame_sink(player, on_frame, NULL, 20);

	AVCodecParserContext *parser = av_parser_init(hevc ? AV_CODEC_ID_HEVC : AV_CODEC_ID_H264);
	AVCodecContext *pctx = avcodec_alloc_context3(NULL);
	uint8_t *cur = data;
	long left = size;
	int frames = 0, errors = 0;
	char snap[600];
	while(left > 0)
	{
		uint8_t *out = NULL;
		int out_size = 0;
		int used = av_parser_parse2(parser, pctx, &out, &out_size, cur, (int)left, AV_NOPTS_VALUE, AV_NOPTS_VALUE, 0);
		cur += used;
		left -= used;
		if(out_size > 0)
		{
			if(aa_player_video_sample(player, out, (size_t)out_size) != 0)
				errors++;
			frames++;
			Sleep(16);
			if(fs_test && frames == 100)
			{
				HWND hwnd = FindWindowW(L"AcikAkisOyunPenceresi", NULL);
				if(hwnd)
					GetWindowRect(hwnd, &windowed);
			}
			if(fs_test && frames == 120)
				aa_player_set_fullscreen(player, 1);
			if(fs_test && frames == 200)
				fs_ok &= check_fullscreen(1, NULL);
			if(fs_test && frames == 300)
				aa_player_set_fullscreen(player, 0);
			if(fs_test && frames == 360)
				fs_ok &= check_fullscreen(0, &windowed);
			if(frames == 240)
			{
				snprintf(snap, sizeof(snap), "%s/ekran.bmp", out_dir);
				aa_player_debug_snapshot(player, snap);
			}
		}
	}
	/* son kare de çözülsün */
	aa_player_video_sample(player, (const uint8_t *)"\0\0\0\1", 0);
	Sleep(500);
	printf("SONUÇ: kare %d, hata %d, çözücü %d, ölçekleyici %d, okuma karesi %d\n", frames, errors,
			aa_player_debug_decoder(player), aa_player_debug_scaler(player), ocr_frames);
	if(fs_test)
		printf("SONUÇ TAM EKRAN: %s\n", fs_ok ? "GEÇTİ" : "KALDI");
	aa_player_set_frame_sink(player, NULL, NULL, 0);
	aa_player_end_stream(player);
	aa_player_destroy(player);
	av_parser_close(parser);
	avcodec_free_context(&pctx);
	free(data);
	return 0;
}

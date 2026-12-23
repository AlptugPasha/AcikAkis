/* SPDX-License-Identifier: AGPL-3.0-only */
/* AçıkAkış test aracı: oyun penceresini PS5'siz denemek için yapay bir Annex-B video üretir (ince çizgiler, yazıya
 * benzer bloklar, hareketli şerit). Yalnız geliştirmede kullanılır; MSYS2'nin paylaşımlı FFmpeg'iyle derlenir.
 *   acikakis_testvideo <h264|hevc> <genişlik> <yükseklik> <kare sayısı> <çıkış> */
#include <libavcodec/avcodec.h>
#include <libavutil/imgutils.h>
#include <libavutil/opt.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void paint(AVFrame *f, int n)
{
	int w = f->width, h = f->height;
	for(int y = 0; y < h; y++)
	{
		uint8_t *row = f->data[0] + y * f->linesize[0];
		for(int x = 0; x < w; x++)
		{
			int v = (x * 255) / w;
			/* ince dama ve çizgiler: ölçekleyicinin keskinliğini görmek için */
			if((x / 4 + y / 4) % 2 == 0 && y < h / 3)
				v = 235;
			else if(y < h / 3)
				v = 16;
			if(y > h / 3 && y < h / 3 + 3)
				v = 235;
			if(x % 97 == 0)
				v = 200;
			/* yazı satırına benzer bloklar (alt bant) */
			if(y > h * 3 / 4 && y < h * 3 / 4 + h / 24)
			{
				int cx = x / (w / 64);
				if(((cx * 7 + n / 30) % 5) != 0 && (x % (w / 64)) < (w / 64) * 2 / 3)
					v = 235;
			}
			/* hareketli şerit */
			if(abs(x - (n * 8) % w) < 6)
				v = 128;
			row[x] = (uint8_t)v;
		}
	}
	for(int y = 0; y < h / 2; y++)
	{
		uint8_t *u = f->data[1] + y * f->linesize[1];
		uint8_t *vv = f->data[2] + y * f->linesize[2];
		for(int x = 0; x < w / 2; x++)
		{
			u[x] = (uint8_t)(128 + ((x * 64) / (w / 2)) - 32);
			vv[x] = (uint8_t)(128 + ((y * 64) / (h / 2)) - 32);
		}
	}
}

int main(int argc, char **argv)
{
	if(argc < 6)
	{
		fprintf(stderr, "kullanım: %s <h264|hevc> <genişlik> <yükseklik> <kare> <çıkış>\n", argv[0]);
		return 2;
	}
	int hevc = strcmp(argv[1], "hevc") == 0;
	int w = atoi(argv[2]), h = atoi(argv[3]), frames = atoi(argv[4]);
	const char *names_h264[] = { "libx264", "h264_mf", "h264_nvenc", NULL };
	const char *names_hevc[] = { "libx265", "hevc_mf", "hevc_nvenc", NULL };
	const char **names = hevc ? names_hevc : names_h264;
	const AVCodec *codec = NULL;
	AVCodecContext *ctx = NULL;
	for(int i = 0; names[i]; i++)
	{
		codec = avcodec_find_encoder_by_name(names[i]);
		if(!codec)
			continue;
		ctx = avcodec_alloc_context3(codec);
		ctx->width = w;
		ctx->height = h;
		ctx->time_base = (AVRational){ 1, 60 };
		ctx->framerate = (AVRational){ 60, 1 };
		ctx->pix_fmt = AV_PIX_FMT_YUV420P;
		ctx->gop_size = 60;
		ctx->max_b_frames = 0;
		ctx->bit_rate = 8000000;
		ctx->color_range = AVCOL_RANGE_MPEG;
		ctx->colorspace = AVCOL_SPC_BT709;
		if(strstr(names[i], "lib"))
			av_opt_set(ctx->priv_data, "preset", "fast", 0);
		if(strstr(names[i], "_mf") || strstr(names[i], "nvenc"))
			ctx->pix_fmt = AV_PIX_FMT_NV12;
		if(avcodec_open2(ctx, codec, NULL) == 0)
		{
			fprintf(stderr, "kodlayıcı: %s\n", names[i]);
			break;
		}
		avcodec_free_context(&ctx);
		codec = NULL;
	}
	if(!ctx)
	{
		fprintf(stderr, "kodlayıcı yok\n");
		return 1;
	}
	FILE *out = fopen(argv[5], "wb");
	AVFrame *f = av_frame_alloc();
	f->width = w;
	f->height = h;
	f->format = AV_PIX_FMT_YUV420P;
	av_frame_get_buffer(f, 32);
	AVFrame *nv = NULL;
	if(ctx->pix_fmt == AV_PIX_FMT_NV12)
	{
		nv = av_frame_alloc();
		nv->width = w;
		nv->height = h;
		nv->format = AV_PIX_FMT_NV12;
		av_frame_get_buffer(nv, 32);
	}
	AVPacket *pkt = av_packet_alloc();
	for(int n = 0; n <= frames; n++)
	{
		AVFrame *send = NULL;
		if(n < frames)
		{
			av_frame_make_writable(f);
			paint(f, n);
			f->pts = n;
			send = f;
			if(nv)
			{
				av_frame_make_writable(nv);
				for(int y = 0; y < h; y++)
					memcpy(nv->data[0] + y * nv->linesize[0], f->data[0] + y * f->linesize[0], (size_t)w);
				for(int y = 0; y < h / 2; y++)
					for(int x = 0; x < w / 2; x++)
					{
						nv->data[1][y * nv->linesize[1] + 2 * x] = f->data[1][y * f->linesize[1] + x];
						nv->data[1][y * nv->linesize[1] + 2 * x + 1] = f->data[2][y * f->linesize[2] + x];
					}
				nv->pts = n;
				send = nv;
			}
		}
		avcodec_send_frame(ctx, send);
		while(avcodec_receive_packet(ctx, pkt) == 0)
		{
			fwrite(pkt->data, 1, (size_t)pkt->size, out);
			av_packet_unref(pkt);
		}
	}
	fclose(out);
	return 0;
}

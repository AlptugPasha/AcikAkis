/* SPDX-License-Identifier: AGPL-3.0-only */
/* AçıkAkış oyun penceresi (bkz. acikakis_player.h). */

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#define SDL_MAIN_HANDLED

#include "acikakis_player.h"

#include <winsock2.h>
#include <windows.h>
#include <windowsx.h>
#include <d3d11_1.h>
#include <dxgi1_6.h>
#include <d3dcompiler.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <shellscalingapi.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <deque>
#include <functional>
#include <future>
#include <memory>
#include <map>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

extern "C" {
#include <chiaki/controller.h>
#include <chiaki/orientation.h>
#include <chiaki/session.h>
#include <libavcodec/avcodec.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>
#include <libavutil/imgutils.h>
#include <libavutil/pixdesc.h>
#include <libswscale/swscale.h>
}

#include <SDL3/SDL.h>
#include <SDL3/SDL_main.h>

namespace {

template <typename T> void SafeRelease(T *&p)
{
	if(p)
	{
		p->Release();
		p = nullptr;
	}
}

uint64_t NowUs()
{
	return (uint64_t)std::chrono::duration_cast<std::chrono::microseconds>(
			std::chrono::steady_clock::now().time_since_epoch()).count();
}

std::wstring Utf8ToWide(const char *s)
{
	if(!s)
		return L"";
	int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, nullptr, 0);
	if(n <= 0)
		return L"";
	std::wstring w((size_t)n - 1, L'\0');
	MultiByteToWideChar(CP_UTF8, 0, s, -1, &w[0], n);
	return w;
}

/* NVIDIA RTX Video Super Resolution: VideoProcessor akış uzantısı (sürücü 530+). */
const GUID kNvidiaPpeInterface = { 0xd43ce1b3, 0x1f4b, 0x48ac, { 0xba, 0xee, 0xc3, 0xc2, 0x53, 0x75, 0xe6, 0xf7 } };
struct NvidiaVsrExtension
{
	UINT version;
	UINT method;
	UINT enable;
};

/* Intel Video Super Resolution (Intel Arc / Iris Xe, sürücü 31+). */
const GUID kIntelVpeInterface = { 0xedd1d4b9, 0x8659, 0x4cbc, { 0xa4, 0xd6, 0x98, 0x97, 0xb5, 0x6c, 0x7a, 0x15 } };
struct IntelVpeExtension
{
	UINT function;
	void *param;
};
enum : UINT
{
	kIntelVpeFnVersion = 0x01,
	kIntelVpeFnMode = 0x20,
	kIntelVpeFnScaling = 0x37,
	kIntelVpeVersion3 = 0x0003,
	kIntelVpeModeNone = 0x0,
	kIntelVpeModePreproc = 0x01,
	kIntelVpeScalingDefault = 0x0,
	kIntelVpeScalingSuperResolution = 0x2
};

const char kShaderSource[] = R"HLSL(
Texture2D src : register(t0);
SamplerState linearSampler : register(s0);
cbuffer Params : register(b0)
{
	float2 srcSize;
	float2 invSrcSize;
	float sharpness;
	float mode;      // 0: çift doğrusal, 1: Lanczos-2 (keskinleştirme ikisinde de, sharpness > 0 ise)
	float2 pad;
};

struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

VSOut vs_main(uint id : SV_VertexID)
{
	VSOut o;
	float2 uv = float2((id << 1) & 2, id & 2);
	o.uv = uv;
	o.pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
	return o;
}

float lanczos2(float x)
{
	x = abs(x);
	if(x < 1e-5) return 1.0;
	if(x >= 2.0) return 0.0;
	float px = 3.14159265 * x;
	return 2.0 * sin(px) * sin(px * 0.5) / (px * px);
}

float3 fetch(float2 p)
{
	int2 ip = int2(clamp(p, float2(0, 0), srcSize - 1));
	return src.Load(int3(ip, 0)).rgb;
}

float4 ps_main(VSOut i) : SV_Target
{
	float3 col;
	if(mode < 0.5)
		col = src.SampleLevel(linearSampler, i.uv, 0).rgb;
	else
	{
	float2 p = i.uv * srcSize - 0.5;
	float2 f = frac(p);
	float2 base = floor(p);
	float3 acc = 0;
	float wsum = 0;
	float3 mn = 10, mx = -10;
	[unroll] for(int y = -1; y <= 2; y++)
	{
		float wy = lanczos2((float)y - f.y);
		[unroll] for(int x = -1; x <= 2; x++)
		{
			float w = lanczos2((float)x - f.x) * wy;
			float3 c = fetch(base + float2(x, y));
			acc += c * w;
			wsum += w;
			if(x >= 0 && x <= 1 && y >= 0 && y <= 1)
			{
				mn = min(mn, c);
				mx = max(mx, c);
			}
		}
	}
	col = acc / max(wsum, 1e-4);
	// Halkalanma olmasın: en yakın dört kaynak pikselin aralığında kalır.
	col = clamp(col, mn, mx);
	}

	if(sharpness > 0.001)
	{
		// Uyarlamalı keskinleştirme (CAS benzeri): düz alanlarda güçlü, kenarlarda ölçülü.
		float2 d = invSrcSize;
		float3 n = src.SampleLevel(linearSampler, i.uv + float2(0, -d.y), 0).rgb;
		float3 s = src.SampleLevel(linearSampler, i.uv + float2(0,  d.y), 0).rgb;
		float3 e = src.SampleLevel(linearSampler, i.uv + float2( d.x, 0), 0).rgb;
		float3 w = src.SampleLevel(linearSampler, i.uv + float2(-d.x, 0), 0).rgb;
		float3 lmin = min(min(min(n, s), min(e, w)), col);
		float3 lmax = max(max(max(n, s), max(e, w)), col);
		float3 amp = saturate(min(lmin, 1.0 - lmax) / max(lmax, 1e-4));
		amp = sqrt(amp);
		// Gürültü eşiği: sıkıştırma karıncalanması (1-3/255 kadar dalgalanma) keskinleştirilmez; kenar ve dokular etkilenmez.
		float3 contrast = lmax - lmin;
		amp *= smoothstep(0.012, 0.045, max(contrast.r, max(contrast.g, contrast.b)));
		float3 wgt = -amp * lerp(0.125, 0.2, sharpness);
		col = saturate((col + (n + s + e + w) * wgt) / (1.0 + 4.0 * wgt));
	}
	return float4(col, 1);
}
)HLSL";

struct ShaderParams
{
	float srcW, srcH, invW, invH;
	float sharpness, mode, pad0, pad1;
};

typedef HRESULT(WINAPI *PFN_D3DCompile)(LPCVOID, SIZE_T, LPCSTR, const D3D_SHADER_MACRO *, ID3DInclude *, LPCSTR, LPCSTR,
		UINT, UINT, ID3DBlob **, ID3DBlob **);

/* Kol verisinin geç gelmesini ölçer. DualSense her raporda kendi saatini gönderir (SDL: sensor_timestamp); rapor
 * bilgisayara vardığında SDL kendi saatini yazar (olay zamanı). İkisinin farkı normalde sabittir; Bluetooth raporları
 * bekletip toplu gönderince (dizüstülerde Wi-Fi ile aynı kartı paylaşırken, yayın ağı yorarken) fark büyür. Fark,
 * son 10 saniyenin en küçüğüne göre ölçülür: saat kayması birikmez. Kullanıcının videosunda (2026-12-14) L3 sola
 * itildikten 2,2 sn sonra üç hamle birden işlendi; bu ölçü o gecikmenin kolda mı uygulamada mı olduğunu söyler. */
struct LagMeter
{
	bool started = false;
	int64_t baseline = 0, window_min = 0;
	uint64_t window_start = 0;
	/* Dönüş: bu raporun ne kadar geç geldiği (ms). */
	int Feed(uint64_t host_ns, uint64_t device_ns)
	{
		int64_t offset = (int64_t)(host_ns - device_ns);
		if(!started)
		{
			started = true;
			baseline = window_min = offset;
			window_start = host_ns;
			return 0;
		}
		if(offset < window_min)
			window_min = offset;
		if(offset < baseline)
			baseline = offset;
		int late = (int)((offset - baseline) / 1000000);
		if(host_ns - window_start >= 10000000000ull)
		{
			baseline = window_min;
			window_min = offset;
			window_start = host_ns;
		}
		return late;
	}
};

/* Kol: tek bir SDL denetleyicisi ve PS5'e gidecek durumu. */
struct Pad
{
	LagMeter lag;
	SDL_Gamepad *controller = nullptr;
	SDL_JoystickID id = -1;
	ChiakiControllerState state;
	ChiakiOrientationTracker orientation;
	ChiakiAccelNewZero accel_zero;
	ChiakiAccelNewZero real_accel;
	uint32_t last_motion_ts = 0;
	std::map<std::pair<int, int>, uint8_t> touches;
	bool dualsense = false;
	std::string name;
};

const int kTouchpadMaxX = 1920;
const int kTouchpadMaxY = 1079;

} // namespace

struct aa_player
{
	aa_player_config cfg{};
	std::mutex cfg_mutex;
	aa_player_event_cb event_cb = nullptr;
	aa_player_log_cb log_cb = nullptr;
	void *user = nullptr;

	/* --- Pencere --- */
	std::thread window_thread;
	HWND hwnd = nullptr;
	HANDLE window_ready = nullptr;
	std::atomic<bool> fullscreen{ false };
	WINDOWPLACEMENT saved_placement{ sizeof(WINDOWPLACEMENT) };
	std::atomic<bool> has_focus{ false };
	std::atomic<uint64_t> last_mouse_move_us{ 0 };
	std::wstring base_title = L"AçıkAkış";

	/* --- D3D11 --- */
	ID3D11Device *device = nullptr;
	ID3D11DeviceContext *context = nullptr;
	ID3D11VideoDevice *video_device = nullptr;
	ID3D11VideoContext *video_context = nullptr;
	ID3D11VideoContext1 *video_context1 = nullptr;
	IDXGIFactory2 *factory = nullptr;
	IDXGISwapChain1 *swapchain = nullptr;
	HANDLE frame_latency = nullptr;
	bool tearing_supported = false;
	UINT vendor_id = 0;
	std::string adapter_name;
	CRITICAL_SECTION d3d_lock;

	ID3D11Texture2D *backbuffer = nullptr;
	ID3D11RenderTargetView *backbuffer_rtv = nullptr;
	UINT bb_width = 0, bb_height = 0;

	/* VideoProcessor: çıkış (kaynak -> pencere) ve dönüştürme (kaynak -> kaynak boyunda BGRA). */
	struct Vp
	{
		ID3D11VideoProcessorEnumerator *enumerator = nullptr;
		ID3D11VideoProcessor *processor = nullptr;
		UINT in_w = 0, in_h = 0, out_w = 0, out_h = 0;
		int vsr_state = -1; /* -1 bilinmiyor, 0 kapalı, 1 NVIDIA açık, 2 Intel açık */
		ID3D11VideoProcessorOutputView *output_view = nullptr;
		ID3D11Resource *output_resource = nullptr;
	} vp_out, vp_conv;
	struct InputView
	{
		ID3D11Texture2D *texture;
		UINT slice;
		ID3D11VideoProcessorEnumerator *enumerator;
		ID3D11VideoProcessorInputView *view;
	};
	std::vector<InputView> input_views;
	bool vsr_nvidia_failed = false;
	bool vsr_intel_failed = false;

	/* Kaynak boyunda BGRA doku (gölgelendirici girişi ve okuma karesi). */
	ID3D11Texture2D *src_bgra = nullptr;
	ID3D11ShaderResourceView *src_srv = nullptr;
	ID3D11Texture2D *staging = nullptr;
	UINT src_w = 0, src_h = 0;

	/* VSR/VideoProcessor çıkışı keskinleştirilecekse önce buraya (pencere boyunda) çizilir, sonra gölgelendiriciyle
	 * pencereye geçer. */
	ID3D11Texture2D *post_tex = nullptr;
	ID3D11ShaderResourceView *post_srv = nullptr;
	UINT post_w = 0, post_h = 0;

	ID3D11VertexShader *vs = nullptr;
	ID3D11PixelShader *ps = nullptr;
	ID3D11Buffer *cbuffer = nullptr;
	ID3D11SamplerState *sampler = nullptr;
	bool shaders_ok = false;

	/* --- Çizim iş parçacığı --- */
	std::thread render_thread;
	std::mutex frame_mutex;
	std::condition_variable frame_cv;
	AVFrame *pending = nullptr;
	AVFrame *current = nullptr;
	std::atomic<bool> stop{ false };
	std::atomic<bool> resize_pending{ true };
	std::atomic<bool> redraw{ false };

	/* --- Çözücü (libchiaki'nin görüntü iş parçacığında) --- */
	std::mutex decoder_mutex;
	AVCodecContext *codec = nullptr;
	AVBufferRef *hw_device = nullptr;
	AVPacket *packet = nullptr;
	AVFrame *frame = nullptr;
	int stream_codec = 0;
	int stream_w = 0, stream_h = 0, stream_fps = 0, stream_bitrate = 0;
	std::atomic<int> decoder_kind{ 0 }; /* 0 yok, 1 D3D11VA, 2 yazılım */
	SwsContext *sws = nullptr;
	std::vector<uint8_t> sw_bgra;
	int sw_stride = 0;
	std::atomic<bool> sw_frame_ready{ false };

	/* --- Okuma karesi --- */
	std::mutex sink_mutex;
	aa_player_frame_cb frame_cb = nullptr;
	void *frame_user = nullptr;
	uint64_t ocr_interval_us = 0;
	uint64_t ocr_last_us = 0;

	/* --- İstatistik --- */
	std::atomic<uint64_t> bytes_received{ 0 };
	std::atomic<uint32_t> frames_decoded{ 0 };
	std::atomic<uint32_t> frames_presented{ 0 };
	std::atomic<uint32_t> decode_errors{ 0 };
	std::atomic<int> scaler_kind{ 0 }; /* 0 çift doğrusal, 1 RTX VSR, 2 Intel VSR, 3 Lanczos */
	uint64_t stats_last_us = 0;
	std::string last_status;

	/* --- Ses --- */
	std::thread audio_thread;
	std::mutex audio_mutex;
	std::condition_variable audio_cv;
	std::deque<int16_t> audio_ring;
	uint32_t audio_channels = 2;
	uint32_t audio_rate = 48000;
	std::atomic<bool> audio_format_changed{ false };

	/* --- Kol --- */
	std::thread input_thread;
	std::mutex session_mutex;
	ChiakiSession *session = nullptr;
	std::mutex command_mutex;
	std::vector<std::function<void()>> commands;
	std::vector<Pad *> pads;
	ChiakiControllerState last_sent;
	bool last_sent_valid = false;
	/* Bırakılmadan önce PS5'e hiç gitmemiş basışlar (kol iş parçacığı bir an takılınca basış ve bırakış aynı turda gelir;
	 * eskiden yalnız son durum gönderildiği için bu basışlar kayboluyordu). */
	std::atomic<int> rescued_presses{ 0 };
	/* Kol gecikmesi (oturum boyunca en kötüsü, ms): kolun bağlantısında (Bluetooth) ve bu uygulamanın kol iş parçacığında. */
	std::atomic<int> pad_link_lag_max{ 0 }, pad_link_lag_count{ 0 }, pad_app_lag_max{ 0 };
	uint64_t pad_lag_logged_ns = 0;
	std::atomic<bool> motion_reset_requested{ false };

	/* Yalnız testler. */
	std::function<void(const ChiakiControllerState &)> test_sent;
	std::mutex snapshot_mutex;
	std::string snapshot_path;

	void Log(int level, const char *fmt, ...)
	{
		if(!log_cb)
			return;
		char line[512];
		va_list args;
		va_start(args, fmt);
		vsnprintf(line, sizeof(line), fmt, args);
		va_end(args);
		log_cb(level, line, user);
	}

	void Event(int ev, int value, const char *text)
	{
		if(event_cb)
			event_cb(ev, value, text, user);
	}

	aa_player_config Config()
	{
		std::lock_guard<std::mutex> lock(cfg_mutex);
		return cfg;
	}
};

/* ========================================================================== */
/* Pencere                                                                    */
/* ========================================================================== */

#define AA_WM_FULLSCREEN (WM_APP + 1)
#define AA_WM_SHOW (WM_APP + 2)
#define AA_WM_TITLE (WM_APP + 3)
#define AA_WM_QUIT (WM_APP + 4)

static const wchar_t kWindowClass[] = L"AcikAkisOyunPenceresi";

/* track: kullanıcının seçimi (F11, Alt+Enter, çift tık, ayarlar) yapılandırmaya da yazılır; pencere gizlenirken ya da
 * kapatılırken yapılan geçici çıkış yazılmaz, bir sonraki gösterişte seçilen kip geri gelir. Gizli pencere tam ekrana
 * alınmaz (yoksa bağlantı kurulmadan kara ekran öne gelirdi); gösterilince uygulanır. */
static void ApplyFullscreen(aa_player *p, bool on, bool track = true)
{
	HWND hwnd = p->hwnd;
	if(!hwnd)
		return;
	if(track)
	{
		bool changed;
		{
			std::lock_guard<std::mutex> lock(p->cfg_mutex);
			changed = p->cfg.fullscreen != (on ? 1 : 0);
			p->cfg.fullscreen = on ? 1 : 0;
		}
		/* Olay kullanıcının seçtiği kipi bildirir (geçici gizleme bildirilmez). */
		if(changed)
			p->Event(AA_PLAYER_EVENT_FULLSCREEN, on ? 1 : 0, nullptr);
	}
	if(on && !IsWindowVisible(hwnd))
		return;
	bool was = p->fullscreen.load();
	if(on == was)
		return;
	if(on)
	{
		p->saved_placement.length = sizeof(WINDOWPLACEMENT);
		GetWindowPlacement(hwnd, &p->saved_placement);
		MONITORINFO mi{ sizeof(MONITORINFO) };
		GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), &mi);
		SetWindowLongPtrW(hwnd, GWL_STYLE, (GetWindowLongPtrW(hwnd, GWL_STYLE) & ~WS_OVERLAPPEDWINDOW) | WS_POPUP);
		SetWindowPos(hwnd, HWND_TOP, mi.rcMonitor.left, mi.rcMonitor.top, mi.rcMonitor.right - mi.rcMonitor.left,
				mi.rcMonitor.bottom - mi.rcMonitor.top, SWP_NOOWNERZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
	}
	else
	{
		SetWindowLongPtrW(hwnd, GWL_STYLE, (GetWindowLongPtrW(hwnd, GWL_STYLE) & ~WS_POPUP) | WS_OVERLAPPEDWINDOW);
		SetWindowPlacement(hwnd, &p->saved_placement);
		SetWindowPos(hwnd, nullptr, 0, 0, 0, 0,
				SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
	}
	p->fullscreen = on;
	p->resize_pending = true;
	p->frame_cv.notify_all();
}

static LRESULT CALLBACK WindowProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
	aa_player *p = (aa_player *)GetWindowLongPtrW(hwnd, GWLP_USERDATA);
	switch(msg)
	{
		case WM_NCCREATE:
		{
			CREATESTRUCTW *cs = (CREATESTRUCTW *)lp;
			SetWindowLongPtrW(hwnd, GWLP_USERDATA, (LONG_PTR)cs->lpCreateParams);
			break;
		}
		case WM_SIZE:
			if(p)
			{
				p->resize_pending = true;
				p->frame_cv.notify_all();
			}
			return 0;
		case WM_ERASEBKGND:
			return 1;
		case WM_PAINT:
		{
			PAINTSTRUCT ps;
			BeginPaint(hwnd, &ps);
			EndPaint(hwnd, &ps);
			if(p)
			{
				p->redraw = true;
				p->frame_cv.notify_all();
			}
			return 0;
		}
		case WM_GETMINMAXINFO:
		{
			MINMAXINFO *mm = (MINMAXINFO *)lp;
			mm->ptMinTrackSize.x = 320;
			mm->ptMinTrackSize.y = 200;
			return 0;
		}
		case WM_SETFOCUS:
			if(p)
				p->has_focus = true;
			break;
		case WM_KILLFOCUS:
			if(p)
				p->has_focus = false;
			break;
		case WM_MOUSEMOVE:
			if(p)
				p->last_mouse_move_us = NowUs();
			break;
		case WM_SETCURSOR:
			if(p && LOWORD(lp) == HTCLIENT && p->fullscreen && NowUs() - p->last_mouse_move_us > 2000000)
			{
				SetCursor(nullptr);
				return TRUE;
			}
			break;
		case WM_LBUTTONDBLCLK:
			if(p)
				ApplyFullscreen(p, !p->fullscreen);
			return 0;
		case WM_KEYDOWN:
			if(p && wp == VK_F11)
			{
				ApplyFullscreen(p, !p->fullscreen);
				return 0;
			}
			if(p && wp == VK_ESCAPE && p->fullscreen && !p->Config().keyboard)
			{
				ApplyFullscreen(p, false);
				return 0;
			}
			break;
		case WM_SYSKEYDOWN:
			if(p && wp == VK_RETURN && (lp & (1 << 29)))
			{
				ApplyFullscreen(p, !p->fullscreen);
				return 0;
			}
			break;
		case WM_SYSCHAR:
			if(wp == VK_RETURN)
				return 0; /* Alt+Enter bip sesi çıkmasın */
			break;
		case WM_CLOSE:
			if(p)
			{
				ApplyFullscreen(p, false, false);
				ShowWindow(hwnd, SW_HIDE);
				p->Event(AA_PLAYER_EVENT_CLOSED, 0, nullptr);
			}
			return 0;
		case AA_WM_FULLSCREEN:
			if(p)
				ApplyFullscreen(p, wp != 0);
			return 0;
		case AA_WM_SHOW:
			if(wp)
			{
				ShowWindow(hwnd, IsWindowVisible(hwnd) ? SW_SHOW : SW_SHOWNORMAL);
				if(p && p->Config().fullscreen)
					ApplyFullscreen(p, true, false);
				SetForegroundWindow(hwnd);
			}
			else
			{
				if(p)
					ApplyFullscreen(p, false, false);
				ShowWindow(hwnd, SW_HIDE);
			}
			return 0;
		case AA_WM_TITLE:
		{
			wchar_t *title = (wchar_t *)lp;
			if(title)
			{
				SetWindowTextW(hwnd, title);
				free(title);
			}
			return 0;
		}
		case AA_WM_QUIT:
			DestroyWindow(hwnd);
			return 0;
		case WM_DESTROY:
			PostQuitMessage(0);
			return 0;
	}
	return DefWindowProcW(hwnd, msg, wp, lp);
}

static void WindowThread(aa_player *p)
{
	SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
	HINSTANCE inst = GetModuleHandleW(nullptr);
	WNDCLASSEXW wc{ sizeof(WNDCLASSEXW) };
	wc.style = CS_DBLCLKS;
	wc.lpfnWndProc = WindowProc;
	wc.hInstance = inst;
	wc.hCursor = LoadCursorW(nullptr, MAKEINTRESOURCEW(32512) /* IDC_ARROW */);
	wc.hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH);
	wc.lpszClassName = kWindowClass;
	/* .NET uygulama kabuğunun simgesi (32512); yoksa varsayılan. */
	wc.hIcon = LoadIconW(inst, MAKEINTRESOURCEW(32512));
	if(!wc.hIcon)
		wc.hIcon = LoadIconW(nullptr, MAKEINTRESOURCEW(32512) /* IDI_APPLICATION */);
	wc.hIconSm = wc.hIcon;
	RegisterClassExW(&wc);

	aa_player_config cfg = p->Config();
	UINT dpi = 96;
	{
		HDC dc = GetDC(nullptr);
		dpi = (UINT)GetDeviceCaps(dc, LOGPIXELSX);
		ReleaseDC(nullptr, dc);
	}
	int w = cfg.window_w > 0 ? cfg.window_w : MulDiv(1280, (int)dpi, 96);
	int h = cfg.window_h > 0 ? cfg.window_h : MulDiv(720, (int)dpi, 96);
	RECT r{ 0, 0, w, h };
	AdjustWindowRectEx(&r, WS_OVERLAPPEDWINDOW, FALSE, 0);
	int ww = r.right - r.left, wh = r.bottom - r.top;
	int x = CW_USEDEFAULT, y = CW_USEDEFAULT;
	if(cfg.window_w > 0 && cfg.window_h > 0)
	{
		x = cfg.window_x;
		y = cfg.window_y;
	}
	else
	{
		RECT work;
		SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
		x = work.left + std::max(0L, (work.right - work.left - ww) / 2);
		y = work.top + std::max(0L, (work.bottom - work.top - wh) / 2);
	}
	p->hwnd = CreateWindowExW(0, kWindowClass, p->base_title.c_str(), WS_OVERLAPPEDWINDOW, x, y, ww, wh, nullptr, nullptr, inst, p);
	SetEvent(p->window_ready);
	if(!p->hwnd)
		return;
	MSG msg;
	while(GetMessageW(&msg, nullptr, 0, 0) > 0)
	{
		TranslateMessage(&msg);
		DispatchMessageW(&msg);
	}
	p->hwnd = nullptr;
}

/* ========================================================================== */
/* D3D11                                                                      */
/* ========================================================================== */

static void D3DLock(void *ctx)
{
	EnterCriticalSection(&((aa_player *)ctx)->d3d_lock);
}

static void D3DUnlock(void *ctx)
{
	LeaveCriticalSection(&((aa_player *)ctx)->d3d_lock);
}

static IDXGIAdapter1 *PickAdapter(IDXGIFactory2 *factory)
{
	/* Hibrit dizüstülerde (Optimus) yüksek performanslı kart (RTX) seçilir: VSR ve NVDEC orada. */
	IDXGIFactory6 *f6 = nullptr;
	IDXGIAdapter1 *adapter = nullptr;
	if(SUCCEEDED(factory->QueryInterface(__uuidof(IDXGIFactory6), (void **)&f6)))
	{
		f6->EnumAdapterByGpuPreference(0, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, __uuidof(IDXGIAdapter1), (void **)&adapter);
		f6->Release();
	}
	if(!adapter)
		factory->EnumAdapters1(0, &adapter);
	return adapter;
}

static bool CreateShaders(aa_player *p)
{
	HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
	if(!compiler)
	{
		p->Log(1, "AçıkAkış: d3dcompiler_47.dll yok; Lanczos ölçekleyici kapalı");
		return false;
	}
	PFN_D3DCompile compile = (PFN_D3DCompile)(void *)GetProcAddress(compiler, "D3DCompile");
	if(!compile)
		return false;
	ID3DBlob *vsb = nullptr, *psb = nullptr, *err = nullptr;
	HRESULT hr = compile(kShaderSource, sizeof(kShaderSource) - 1, "aa", nullptr, nullptr, "vs_main", "vs_4_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &vsb, &err);
	if(FAILED(hr))
	{
		p->Log(0, "AçıkAkış: köşe gölgelendiricisi derlenemedi: %s", err ? (const char *)err->GetBufferPointer() : "?");
		SafeRelease(err);
		return false;
	}
	SafeRelease(err);
	hr = compile(kShaderSource, sizeof(kShaderSource) - 1, "aa", nullptr, nullptr, "ps_main", "ps_4_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &psb, &err);
	if(FAILED(hr))
	{
		p->Log(0, "AçıkAkış: piksel gölgelendiricisi derlenemedi: %s", err ? (const char *)err->GetBufferPointer() : "?");
		SafeRelease(err);
		SafeRelease(vsb);
		return false;
	}
	SafeRelease(err);
	bool ok = SUCCEEDED(p->device->CreateVertexShader(vsb->GetBufferPointer(), vsb->GetBufferSize(), nullptr, &p->vs))
		&& SUCCEEDED(p->device->CreatePixelShader(psb->GetBufferPointer(), psb->GetBufferSize(), nullptr, &p->ps));
	SafeRelease(vsb);
	SafeRelease(psb);
	if(!ok)
		return false;
	D3D11_BUFFER_DESC bd{};
	bd.ByteWidth = sizeof(ShaderParams);
	bd.Usage = D3D11_USAGE_DYNAMIC;
	bd.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
	bd.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
	if(FAILED(p->device->CreateBuffer(&bd, nullptr, &p->cbuffer)))
		return false;
	D3D11_SAMPLER_DESC sd{};
	sd.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
	sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
	sd.MaxLOD = D3D11_FLOAT32_MAX;
	if(FAILED(p->device->CreateSamplerState(&sd, &p->sampler)))
		return false;
	return true;
}

static bool CreateDevice(aa_player *p)
{
	if(FAILED(CreateDXGIFactory1(__uuidof(IDXGIFactory2), (void **)&p->factory)))
	{
		p->Log(0, "AçıkAkış: DXGI açılamadı");
		return false;
	}
	IDXGIAdapter1 *adapter = PickAdapter(p->factory);
	if(adapter)
	{
		DXGI_ADAPTER_DESC1 desc;
		if(SUCCEEDED(adapter->GetDesc1(&desc)))
		{
			p->vendor_id = desc.VendorId;
			char name[256];
			WideCharToMultiByte(CP_UTF8, 0, desc.Description, -1, name, sizeof(name), nullptr, nullptr);
			p->adapter_name = name;
		}
	}
	static const D3D_FEATURE_LEVEL levels[] = { D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_10_1, D3D_FEATURE_LEVEL_10_0 };
	UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT;
	HRESULT hr = D3D11CreateDevice(adapter, adapter ? D3D_DRIVER_TYPE_UNKNOWN : D3D_DRIVER_TYPE_HARDWARE, nullptr, flags,
			levels, 4, D3D11_SDK_VERSION, &p->device, nullptr, &p->context);
	if(FAILED(hr))
	{
		/* Bazı sürücülerde 11_1 desteklenmez. */
		hr = D3D11CreateDevice(adapter, adapter ? D3D_DRIVER_TYPE_UNKNOWN : D3D_DRIVER_TYPE_HARDWARE, nullptr, flags,
				levels + 1, 3, D3D11_SDK_VERSION, &p->device, nullptr, &p->context);
	}
	SafeRelease(adapter);
	if(FAILED(hr))
	{
		p->Log(0, "AçıkAkış: D3D11 aygıtı açılamadı (0x%08lx)", (unsigned long)hr);
		return false;
	}
	ID3D10Multithread *mt = nullptr;
	if(SUCCEEDED(p->context->QueryInterface(__uuidof(ID3D10Multithread), (void **)&mt)))
	{
		mt->SetMultithreadProtected(TRUE);
		mt->Release();
	}
	p->device->QueryInterface(__uuidof(ID3D11VideoDevice), (void **)&p->video_device);
	p->context->QueryInterface(__uuidof(ID3D11VideoContext), (void **)&p->video_context);
	p->context->QueryInterface(__uuidof(ID3D11VideoContext1), (void **)&p->video_context1);

	IDXGIFactory5 *f5 = nullptr;
	if(SUCCEEDED(p->factory->QueryInterface(__uuidof(IDXGIFactory5), (void **)&f5)))
	{
		BOOL allow = FALSE;
		if(SUCCEEDED(f5->CheckFeatureSupport(DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allow, sizeof(allow))))
			p->tearing_supported = allow != FALSE;
		f5->Release();
	}

	p->shaders_ok = CreateShaders(p);
	p->Log(2, "AçıkAkış: D3D11 aygıtı: %s (üretici 0x%04x), video %s, gölgelendirici %s", p->adapter_name.c_str(),
			p->vendor_id, p->video_device ? "var" : "yok", p->shaders_ok ? "hazır" : "yok");
	return true;
}

static bool CreateSwapchain(aa_player *p)
{
	RECT rc;
	GetClientRect(p->hwnd, &rc);
	UINT w = (UINT)std::max(16L, rc.right - rc.left), h = (UINT)std::max(16L, rc.bottom - rc.top);
	DXGI_SWAP_CHAIN_DESC1 sd{};
	sd.Width = w;
	sd.Height = h;
	sd.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
	sd.SampleDesc.Count = 1;
	sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
	sd.BufferCount = 2;
	sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
	sd.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
	sd.Flags = DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT | (p->tearing_supported ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0);
	HRESULT hr = p->factory->CreateSwapChainForHwnd(p->device, p->hwnd, &sd, nullptr, nullptr, &p->swapchain);
	if(FAILED(hr))
	{
		/* Eski Windows: flip-sequential, bayraksız. */
		sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
		sd.Flags = 0;
		p->tearing_supported = false;
		hr = p->factory->CreateSwapChainForHwnd(p->device, p->hwnd, &sd, nullptr, nullptr, &p->swapchain);
	}
	if(FAILED(hr))
	{
		p->Log(0, "AçıkAkış: D3D11 swapchain kurulamadı (0x%08lx)", (unsigned long)hr);
		return false;
	}
	p->factory->MakeWindowAssociation(p->hwnd, DXGI_MWA_NO_ALT_ENTER | DXGI_MWA_NO_WINDOW_CHANGES);
	IDXGISwapChain2 *sc2 = nullptr;
	if((sd.Flags & DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT) && SUCCEEDED(p->swapchain->QueryInterface(__uuidof(IDXGISwapChain2), (void **)&sc2)))
	{
		sc2->SetMaximumFrameLatency(1);
		p->frame_latency = sc2->GetFrameLatencyWaitableObject();
		sc2->Release();
	}
	p->bb_width = 0;
	p->bb_height = 0;
	return true;
}

static void ReleaseBackbuffer(aa_player *p)
{
	SafeRelease(p->vp_out.output_view);
	p->vp_out.output_resource = nullptr;
	SafeRelease(p->backbuffer_rtv);
	SafeRelease(p->backbuffer);
}

static bool EnsureBackbuffer(aa_player *p)
{
	if(!p->swapchain)
		return false;
	if(p->resize_pending.exchange(false))
	{
		RECT rc;
		GetClientRect(p->hwnd, &rc);
		UINT w = (UINT)std::max(16L, rc.right - rc.left), h = (UINT)std::max(16L, rc.bottom - rc.top);
		if(w != p->bb_width || h != p->bb_height)
		{
			ReleaseBackbuffer(p);
			p->context->ClearState();
			p->context->Flush();
			DXGI_SWAP_CHAIN_DESC1 sd;
			p->swapchain->GetDesc1(&sd);
			HRESULT hr = p->swapchain->ResizeBuffers(0, w, h, DXGI_FORMAT_UNKNOWN, sd.Flags);
			if(FAILED(hr))
			{
				p->Log(1, "AçıkAkış: pencere boyu değişemedi (0x%08lx)", (unsigned long)hr);
				return false;
			}
			p->bb_width = w;
			p->bb_height = h;
		}
	}
	if(!p->backbuffer)
	{
		if(FAILED(p->swapchain->GetBuffer(0, __uuidof(ID3D11Texture2D), (void **)&p->backbuffer)))
			return false;
		if(FAILED(p->device->CreateRenderTargetView(p->backbuffer, nullptr, &p->backbuffer_rtv)))
			return false;
		D3D11_TEXTURE2D_DESC d;
		p->backbuffer->GetDesc(&d);
		p->bb_width = d.Width;
		p->bb_height = d.Height;
	}
	return true;
}

static void ReleaseVp(aa_player::Vp &vp)
{
	SafeRelease(vp.output_view);
	vp.output_resource = nullptr;
	SafeRelease(vp.processor);
	SafeRelease(vp.enumerator);
	vp.in_w = vp.in_h = vp.out_w = vp.out_h = 0;
	vp.vsr_state = -1;
}

static void ClearInputViews(aa_player *p, ID3D11VideoProcessorEnumerator *only = nullptr)
{
	for(auto it = p->input_views.begin(); it != p->input_views.end();)
	{
		if(!only || it->enumerator == only)
		{
			it->view->Release();
			it = p->input_views.erase(it);
		}
		else
			++it;
	}
}

static bool EnsureVp(aa_player *p, aa_player::Vp &vp, UINT in_w, UINT in_h, UINT out_w, UINT out_h, UINT fps)
{
	if(!p->video_device || !p->video_context)
		return false;
	if(vp.processor && vp.in_w == in_w && vp.in_h == in_h && vp.out_w == out_w && vp.out_h == out_h)
		return true;
	if(vp.enumerator)
		ClearInputViews(p, vp.enumerator);
	ReleaseVp(vp);
	D3D11_VIDEO_PROCESSOR_CONTENT_DESC cd{};
	cd.InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;
	cd.InputWidth = in_w;
	cd.InputHeight = in_h;
	cd.OutputWidth = out_w;
	cd.OutputHeight = out_h;
	cd.InputFrameRate.Numerator = fps ? fps : 60;
	cd.InputFrameRate.Denominator = 1;
	cd.OutputFrameRate = cd.InputFrameRate;
	cd.Usage = D3D11_VIDEO_USAGE_PLAYBACK_NORMAL;
	if(FAILED(p->video_device->CreateVideoProcessorEnumerator(&cd, &vp.enumerator)))
		return false;
	if(FAILED(p->video_device->CreateVideoProcessor(vp.enumerator, 0, &vp.processor)))
	{
		SafeRelease(vp.enumerator);
		return false;
	}
	vp.in_w = in_w;
	vp.in_h = in_h;
	vp.out_w = out_w;
	vp.out_h = out_h;
	/* Otomatik işlemler kapalı: görüntü PS5'ten geldiği gibi kalsın. */
	p->video_context->VideoProcessorSetStreamAutoProcessingMode(vp.processor, 0, FALSE);
	p->video_context->VideoProcessorSetStreamFrameFormat(vp.processor, 0, D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
	p->video_context->VideoProcessorSetStreamOutputRate(vp.processor, 0, D3D11_VIDEO_PROCESSOR_OUTPUT_RATE_NORMAL, FALSE, nullptr);
	return true;
}

static void SetVpColor(aa_player *p, aa_player::Vp &vp, const AVFrame *f)
{
	bool bt601 = f && (f->colorspace == AVCOL_SPC_BT470BG || f->colorspace == AVCOL_SPC_SMPTE170M);
	bool full = f && f->color_range == AVCOL_RANGE_JPEG;
	if(p->video_context1)
	{
		DXGI_COLOR_SPACE_TYPE in = bt601
			? (full ? DXGI_COLOR_SPACE_YCBCR_FULL_G22_LEFT_P601 : DXGI_COLOR_SPACE_YCBCR_STUDIO_G22_LEFT_P601)
			: (full ? DXGI_COLOR_SPACE_YCBCR_FULL_G22_LEFT_P709 : DXGI_COLOR_SPACE_YCBCR_STUDIO_G22_LEFT_P709);
		p->video_context1->VideoProcessorSetStreamColorSpace1(vp.processor, 0, in);
		p->video_context1->VideoProcessorSetOutputColorSpace1(vp.processor, DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709);
	}
	else
	{
		D3D11_VIDEO_PROCESSOR_COLOR_SPACE in{};
		in.YCbCr_Matrix = bt601 ? 0 : 1;
		in.Nominal_Range = full ? D3D11_VIDEO_PROCESSOR_NOMINAL_RANGE_0_255 : D3D11_VIDEO_PROCESSOR_NOMINAL_RANGE_16_235;
		p->video_context->VideoProcessorSetStreamColorSpace(vp.processor, 0, &in);
		D3D11_VIDEO_PROCESSOR_COLOR_SPACE out{};
		out.RGB_Range = 0;
		out.Nominal_Range = D3D11_VIDEO_PROCESSOR_NOMINAL_RANGE_0_255;
		p->video_context->VideoProcessorSetOutputColorSpace(vp.processor, &out);
	}
}

/* VSR açar/kapatır. Dönüş: 1 NVIDIA, 2 Intel, 0 yok. */
static int SetVsr(aa_player *p, aa_player::Vp &vp, bool want)
{
	int target = 0;
	if(want)
	{
		if(p->vendor_id == 0x10DE && !p->vsr_nvidia_failed)
			target = 1;
		else if(p->vendor_id == 0x8086 && !p->vsr_intel_failed)
			target = 2;
	}
	if(vp.vsr_state == target)
		return target;
	/* Önce açık olanı kapat. */
	if(vp.vsr_state == 1)
	{
		NvidiaVsrExtension ext{ 1, 2, 0 };
		p->video_context->VideoProcessorSetStreamExtension(vp.processor, 0, &kNvidiaPpeInterface, sizeof(ext), &ext);
	}
	else if(vp.vsr_state == 2)
	{
		UINT mode = kIntelVpeModeNone;
		IntelVpeExtension ext{ kIntelVpeFnMode, &mode };
		p->video_context->VideoProcessorSetOutputExtension(vp.processor, &kIntelVpeInterface, sizeof(ext), &ext);
	}
	vp.vsr_state = 0;
	if(target == 1)
	{
		NvidiaVsrExtension ext{ 1, 2, 1 };
		HRESULT hr = p->video_context->VideoProcessorSetStreamExtension(vp.processor, 0, &kNvidiaPpeInterface, sizeof(ext), &ext);
		if(FAILED(hr))
		{
			p->vsr_nvidia_failed = true;
			p->Log(1, "AçıkAkış: RTX Video Super Resolution açılamadı (0x%08lx); sürücüyü güncelleyin. Lanczos kullanılacak", (unsigned long)hr);
			return 0;
		}
		p->Log(2, "AçıkAkış: RTX Video Super Resolution açık");
		vp.vsr_state = 1;
	}
	else if(target == 2)
	{
		UINT version = kIntelVpeVersion3, mode = kIntelVpeModePreproc, scaling = kIntelVpeScalingSuperResolution;
		IntelVpeExtension ext{ kIntelVpeFnVersion, &version };
		HRESULT hr = p->video_context->VideoProcessorSetOutputExtension(vp.processor, &kIntelVpeInterface, sizeof(ext), &ext);
		if(SUCCEEDED(hr))
		{
			ext = { kIntelVpeFnMode, &mode };
			hr = p->video_context->VideoProcessorSetOutputExtension(vp.processor, &kIntelVpeInterface, sizeof(ext), &ext);
		}
		if(SUCCEEDED(hr))
		{
			ext = { kIntelVpeFnScaling, &scaling };
			hr = p->video_context->VideoProcessorSetStreamExtension(vp.processor, 0, &kIntelVpeInterface, sizeof(ext), &ext);
		}
		if(FAILED(hr))
		{
			p->vsr_intel_failed = true;
			p->Log(1, "AçıkAkış: Intel Video Super Resolution açılamadı (0x%08lx)", (unsigned long)hr);
			return 0;
		}
		p->Log(2, "AçıkAkış: Intel Video Super Resolution açık");
		vp.vsr_state = 2;
	}
	return vp.vsr_state;
}

static ID3D11VideoProcessorInputView *InputViewFor(aa_player *p, aa_player::Vp &vp, ID3D11Texture2D *tex, UINT slice)
{
	for(auto &iv : p->input_views)
		if(iv.texture == tex && iv.slice == slice && iv.enumerator == vp.enumerator)
			return iv.view;
	D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC d{};
	d.FourCC = 0;
	d.ViewDimension = D3D11_VPIV_DIMENSION_TEXTURE2D;
	d.Texture2D.MipSlice = 0;
	d.Texture2D.ArraySlice = slice;
	ID3D11VideoProcessorInputView *view = nullptr;
	if(FAILED(p->video_device->CreateVideoProcessorInputView(tex, vp.enumerator, &d, &view)))
		return nullptr;
	/* Kod çözücünün doku havuzu küçüktür; önbellek taşmasın. */
	if(p->input_views.size() > 96)
		ClearInputViews(p);
	p->input_views.push_back({ tex, slice, vp.enumerator, view });
	return view;
}

static bool BltVp(aa_player *p, aa_player::Vp &vp, ID3D11Resource *target, const AVFrame *f, const RECT &dest, bool vsr)
{
	if(vp.output_resource != target)
	{
		SafeRelease(vp.output_view);
		D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC od{};
		od.ViewDimension = D3D11_VPOV_DIMENSION_TEXTURE2D;
		if(FAILED(p->video_device->CreateVideoProcessorOutputView(target, vp.enumerator, &od, &vp.output_view)))
			return false;
		vp.output_resource = target;
	}
	ID3D11Texture2D *tex = (ID3D11Texture2D *)f->data[0];
	UINT slice = (UINT)(intptr_t)f->data[1];
	ID3D11VideoProcessorInputView *in = InputViewFor(p, vp, tex, slice);
	if(!in)
		return false;
	SetVpColor(p, vp, f);
	RECT src{ 0, 0, f->width, f->height };
	RECT full{ 0, 0, (LONG)vp.out_w, (LONG)vp.out_h };
	p->video_context->VideoProcessorSetStreamSourceRect(vp.processor, 0, TRUE, &src);
	p->video_context->VideoProcessorSetStreamDestRect(vp.processor, 0, TRUE, &dest);
	p->video_context->VideoProcessorSetOutputTargetRect(vp.processor, TRUE, &full);
	D3D11_VIDEO_COLOR black{};
	black.RGBA.A = 1.0f;
	p->video_context->VideoProcessorSetOutputBackgroundColor(vp.processor, FALSE, &black);
	int vsr_state = SetVsr(p, vp, vsr);
	(void)vsr_state;
	D3D11_VIDEO_PROCESSOR_STREAM stream{};
	stream.Enable = TRUE;
	stream.pInputSurface = in;
	HRESULT hr = p->video_context->VideoProcessorBlt(vp.processor, vp.output_view, 0, 1, &stream);
	return SUCCEEDED(hr);
}

static bool EnsureSourceTexture(aa_player *p, UINT w, UINT h)
{
	if(p->src_bgra && p->src_w == w && p->src_h == h)
		return true;
	SafeRelease(p->src_srv);
	SafeRelease(p->src_bgra);
	SafeRelease(p->staging);
	p->src_w = p->src_h = 0;
	D3D11_TEXTURE2D_DESC td{};
	td.Width = w;
	td.Height = h;
	td.MipLevels = 1;
	td.ArraySize = 1;
	td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
	td.SampleDesc.Count = 1;
	td.Usage = D3D11_USAGE_DEFAULT;
	td.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
	if(FAILED(p->device->CreateTexture2D(&td, nullptr, &p->src_bgra)))
		return false;
	if(FAILED(p->device->CreateShaderResourceView(p->src_bgra, nullptr, &p->src_srv)))
		return false;
	td.Usage = D3D11_USAGE_STAGING;
	td.BindFlags = 0;
	td.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
	if(FAILED(p->device->CreateTexture2D(&td, nullptr, &p->staging)))
		return false;
	p->src_w = w;
	p->src_h = h;
	return true;
}

/* En-boy oranı korunarak pencere içindeki görüntü alanı. */
static RECT Letterbox(UINT out_w, UINT out_h, int src_w, int src_h)
{
	RECT r{ 0, 0, (LONG)out_w, (LONG)out_h };
	if(src_w <= 0 || src_h <= 0)
		return r;
	double sa = (double)src_w / src_h, oa = (double)out_w / out_h;
	if(oa > sa)
	{
		LONG w = (LONG)std::lround(out_h * sa);
		r.left = ((LONG)out_w - w) / 2;
		r.right = r.left + w;
	}
	else
	{
		LONG h = (LONG)std::lround(out_w / sa);
		r.top = ((LONG)out_h - h) / 2;
		r.bottom = r.top + h;
	}
	return r;
}

static bool EnsurePostTexture(aa_player *p, UINT w, UINT h)
{
	if(p->post_tex && p->post_w == w && p->post_h == h)
		return true;
	SafeRelease(p->post_srv);
	SafeRelease(p->post_tex);
	p->post_w = p->post_h = 0;
	D3D11_TEXTURE2D_DESC td{};
	td.Width = w;
	td.Height = h;
	td.MipLevels = 1;
	td.ArraySize = 1;
	td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
	td.SampleDesc.Count = 1;
	td.Usage = D3D11_USAGE_DEFAULT;
	td.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
	if(FAILED(p->device->CreateTexture2D(&td, nullptr, &p->post_tex)))
		return false;
	if(FAILED(p->device->CreateShaderResourceView(p->post_tex, nullptr, &p->post_srv)))
	{
		SafeRelease(p->post_tex);
		return false;
	}
	p->post_w = w;
	p->post_h = h;
	return true;
}

static void DrawShaderFrom(aa_player *p, ID3D11ShaderResourceView *srv, UINT src_w, UINT src_h, const RECT &dest, bool lanczos,
		float sharpness)
{
	D3D11_MAPPED_SUBRESOURCE m;
	if(SUCCEEDED(p->context->Map(p->cbuffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &m)))
	{
		ShaderParams *sp = (ShaderParams *)m.pData;
		sp->srcW = (float)src_w;
		sp->srcH = (float)src_h;
		sp->invW = 1.0f / src_w;
		sp->invH = 1.0f / src_h;
		sp->sharpness = sharpness;
		sp->mode = lanczos ? 1.0f : 0.0f;
		p->context->Unmap(p->cbuffer, 0);
	}
	D3D11_VIEWPORT vpt{ (float)dest.left, (float)dest.top, (float)(dest.right - dest.left), (float)(dest.bottom - dest.top), 0, 1 };
	p->context->OMSetRenderTargets(1, &p->backbuffer_rtv, nullptr);
	p->context->RSSetViewports(1, &vpt);
	p->context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
	p->context->IASetInputLayout(nullptr);
	p->context->VSSetShader(p->vs, nullptr, 0);
	p->context->PSSetShader(p->ps, nullptr, 0);
	p->context->PSSetConstantBuffers(0, 1, &p->cbuffer);
	p->context->PSSetShaderResources(0, 1, &srv);
	p->context->PSSetSamplers(0, 1, &p->sampler);
	p->context->Draw(3, 0);
	ID3D11ShaderResourceView *none = nullptr;
	p->context->PSSetShaderResources(0, 1, &none);
}

static void DrawShader(aa_player *p, const RECT &dest, bool lanczos, float sharpness)
{
	DrawShaderFrom(p, p->src_srv, p->src_w, p->src_h, dest, lanczos, sharpness);
}

/* Geri çağrı kilit tutularak çağrılır: aa_player_set_frame_sink(NULL) süren çağrının bitmesini bekler, oturum
 * bırakıldıktan sonra geri çağrı gelmez. */
static void DeliverOcrFromStaging(aa_player *p)
{
	std::lock_guard<std::mutex> lock(p->sink_mutex);
	if(!p->frame_cb)
		return;
	p->context->CopyResource(p->staging, p->src_bgra);
	D3D11_MAPPED_SUBRESOURCE m;
	if(SUCCEEDED(p->context->Map(p->staging, 0, D3D11_MAP_READ, 0, &m)))
	{
		p->frame_cb((const uint8_t *)m.pData, (int)p->src_w, (int)p->src_h, (int)m.RowPitch, p->frame_user);
		p->context->Unmap(p->staging, 0);
	}
}

static bool OcrDue(aa_player *p)
{
	std::lock_guard<std::mutex> lock(p->sink_mutex);
	if(!p->frame_cb)
		return false;
	uint64_t now = NowUs();
	if(p->ocr_last_us && now - p->ocr_last_us < p->ocr_interval_us)
		return false;
	p->ocr_last_us = now;
	return true;
}

static void UpdateStatus(aa_player *p)
{
	uint64_t now = NowUs();
	if(p->stats_last_us == 0)
	{
		p->stats_last_us = now;
		return;
	}
	uint64_t elapsed = now - p->stats_last_us;
	if(elapsed < 1000000)
		return;
	p->stats_last_us = now;
	double secs = elapsed / 1e6;
	double fps = p->frames_presented.exchange(0) / secs;
	double dec = p->frames_decoded.exchange(0) / secs;
	double mbps = p->bytes_received.exchange(0) * 8.0 / 1e6 / secs;
	static const char *scalers[] = { "Çift doğrusal", "RTX Video Super Resolution", "Intel Video Super Resolution", "Lanczos + keskinleştirme" };
	int sk = std::max(0, std::min(3, p->scaler_kind.load()));
	int dk = p->decoder_kind.load();
	const char *decoder = dk == 1 ? "D3D11VA donanım" : dk == 2 ? "yazılım" : "-";
	char status[256];
	snprintf(status, sizeof(status), "%s · %s · %s · %s", p->adapter_name.c_str(), p->stream_codec ? "H.265" : "H.264", decoder, scalers[sk]);
	if(status != p->last_status)
	{
		p->last_status = status;
		p->Event(AA_PLAYER_EVENT_STATUS, 0, status);
		p->Log(2, "AçıkAkış: görüntü: %s", status);
	}
	if(p->Config().show_stats && p->hwnd)
	{
		wchar_t title[512];
		std::wstring sw = Utf8ToWide(scalers[sk]);
		std::wstring dw = Utf8ToWide(decoder);
		swprintf(title, 512, L"%ls — %dx%d · %.0f/%.0f fps · %ls · %.1f Mbit/sn · %ls · %ls", p->base_title.c_str(), p->stream_w,
				p->stream_h, fps, dec, p->stream_codec ? L"H.265" : L"H.264", mbps, dw.c_str(), sw.c_str());
		PostMessageW(p->hwnd, AA_WM_TITLE, 0, (LPARAM)_wcsdup(title));
	}
}

/* Yalnız testler: arka tamponu BMP olarak yazar (d3d_lock tutulurken çağrılır). */
static void WriteSnapshotIfRequested(aa_player *p)
{
	std::string path;
	{
		std::lock_guard<std::mutex> lock(p->snapshot_mutex);
		path.swap(p->snapshot_path);
	}
	if(path.empty() || !p->backbuffer)
		return;
	D3D11_TEXTURE2D_DESC d;
	p->backbuffer->GetDesc(&d);
	d.Usage = D3D11_USAGE_STAGING;
	d.BindFlags = 0;
	d.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
	d.MiscFlags = 0;
	ID3D11Texture2D *st = nullptr;
	if(FAILED(p->device->CreateTexture2D(&d, nullptr, &st)))
		return;
	p->context->CopyResource(st, p->backbuffer);
	D3D11_MAPPED_SUBRESOURCE m;
	if(SUCCEEDED(p->context->Map(st, 0, D3D11_MAP_READ, 0, &m)))
	{
		FILE *fp = _wfopen(Utf8ToWide(path.c_str()).c_str(), L"wb");
		if(fp)
		{
			BITMAPFILEHEADER fh{};
			BITMAPINFOHEADER ih{};
			ih.biSize = sizeof(ih);
			ih.biWidth = (LONG)d.Width;
			ih.biHeight = -(LONG)d.Height;
			ih.biPlanes = 1;
			ih.biBitCount = 32;
			ih.biCompression = BI_RGB;
			DWORD bytes = d.Width * 4 * d.Height;
			fh.bfType = 0x4D42;
			fh.bfOffBits = sizeof(fh) + sizeof(ih);
			fh.bfSize = fh.bfOffBits + bytes;
			fwrite(&fh, sizeof(fh), 1, fp);
			fwrite(&ih, sizeof(ih), 1, fp);
			for(UINT y = 0; y < d.Height; y++)
				fwrite((const uint8_t *)m.pData + (size_t)y * m.RowPitch, 1, (size_t)d.Width * 4, fp);
			fclose(fp);
		}
		p->context->Unmap(st, 0);
	}
	st->Release();
}

static void RenderFrame(aa_player *p, AVFrame *f, bool fresh)
{
	aa_player_config cfg = p->Config();
	float clear[4] = { 0, 0, 0, 1 };
	EnterCriticalSection(&p->d3d_lock);
	if(!EnsureBackbuffer(p))
	{
		LeaveCriticalSection(&p->d3d_lock);
		return;
	}
	p->context->ClearRenderTargetView(p->backbuffer_rtv, clear);
	if(f)
	{
		RECT dest = Letterbox(p->bb_width, p->bb_height, f->width, f->height);
		UINT dest_w = (UINT)(dest.right - dest.left), dest_h = (UINT)(dest.bottom - dest.top);
		bool upscaling = dest_w > (UINT)f->width + 8 || dest_h > (UINT)f->height + 8;
		bool hw = f->format == AV_PIX_FMT_D3D11;
		bool want_vsr = upscaling && (cfg.upscale == AA_UPSCALE_AUTO || cfg.upscale == AA_UPSCALE_VSR);
		bool can_vsr = (p->vendor_id == 0x10DE && !p->vsr_nvidia_failed) || (p->vendor_id == 0x8086 && !p->vsr_intel_failed);
		bool ocr = fresh && OcrDue(p);
		bool drawn = false;
		/* Keskinlik: büyütme "Kapalı" değilse her durumda uygulanır. 1:1 (ya da küçültme) görüntü gölgelendiriciden
		 * geçer; VSR/VideoProcessor ile büyütülen görüntü önce ara dokuya çizilir, keskinleştirme ondan sonra gelir.
		 * Eskiden keskinlik yalnız Lanczos ile büyütürken çalışıyordu (VSR seçiliyken ya da 1080p ekranda 1080p yayında
		 * hiç etkisi yoktu). */
		float sharp = std::max(0, std::min(100, cfg.sharpness)) / 100.0f;
		bool sharpen = p->shaders_ok && cfg.upscale != AA_UPSCALE_OFF && sharp > 0.001f;
		float shader_sharp = cfg.upscale != AA_UPSCALE_OFF ? sharp : 0.0f;
		if(hw)
		{
			bool need_src = ocr;
			bool use_vp_out = cfg.upscale == AA_UPSCALE_OFF || (want_vsr && can_vsr) || !p->shaders_ok
				|| (cfg.upscale == AA_UPSCALE_VSR) || !upscaling;
			if(sharpen && !upscaling)
				use_vp_out = false;
			if(!use_vp_out)
				need_src = true;
			if(need_src && EnsureSourceTexture(p, (UINT)f->width, (UINT)f->height)
					&& EnsureVp(p, p->vp_conv, (UINT)f->width, (UINT)f->height, (UINT)f->width, (UINT)f->height, (UINT)p->stream_fps))
			{
				RECT whole{ 0, 0, f->width, f->height };
				if(!BltVp(p, p->vp_conv, p->src_bgra, f, whole, false))
					need_src = false;
			}
			else
				need_src = false;
			if(use_vp_out || !need_src)
			{
				if(EnsureVp(p, p->vp_out, (UINT)f->width, (UINT)f->height, p->bb_width, p->bb_height, (UINT)p->stream_fps))
				{
					if(sharpen && upscaling && EnsurePostTexture(p, p->bb_width, p->bb_height)
							&& BltVp(p, p->vp_out, p->post_tex, f, dest, want_vsr))
					{
						RECT whole{ 0, 0, (LONG)p->bb_width, (LONG)p->bb_height };
						DrawShaderFrom(p, p->post_srv, p->bb_width, p->bb_height, whole, false, sharp);
						drawn = true;
					}
					else
						drawn = BltVp(p, p->vp_out, p->backbuffer, f, dest, want_vsr);
					p->scaler_kind = p->vp_out.vsr_state == 1 ? 1 : p->vp_out.vsr_state == 2 ? 2 : 0;
				}
			}
			if(!drawn && need_src && p->shaders_ok)
			{
				bool lanczos = upscaling && cfg.upscale != AA_UPSCALE_OFF;
				DrawShader(p, dest, lanczos, shader_sharp);
				p->scaler_kind = lanczos ? 3 : 0;
				drawn = true;
			}
			if(ocr && need_src)
				DeliverOcrFromStaging(p);
		}
		else if(p->sw_frame_ready)
		{
			/* Yazılım çözme: BGRA bellekte (çözücü iş parçacığı frame_mutex altında yazar). */
			if(EnsureSourceTexture(p, (UINT)f->width, (UINT)f->height))
			{
				if(fresh)
				{
					std::lock_guard<std::mutex> flock(p->frame_mutex);
					if(p->sw_bgra.size() >= (size_t)p->sw_stride * (size_t)f->height)
						p->context->UpdateSubresource(p->src_bgra, 0, nullptr, p->sw_bgra.data(), (UINT)p->sw_stride, 0);
				}
				if(p->shaders_ok)
				{
					bool lanczos = upscaling && cfg.upscale != AA_UPSCALE_OFF;
					DrawShader(p, dest, lanczos, shader_sharp);
					p->scaler_kind = lanczos ? 3 : 0;
					drawn = true;
				}
				if(ocr)
					DeliverOcrFromStaging(p);
			}
		}
		(void)drawn;
	}
	WriteSnapshotIfRequested(p);
	LeaveCriticalSection(&p->d3d_lock);

	UINT sync = cfg.vsync ? 1 : 0;
	UINT flags = (!cfg.vsync && p->tearing_supported) ? DXGI_PRESENT_ALLOW_TEARING : 0;
	HRESULT hr = p->swapchain->Present(sync, flags);
	if(hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET)
		p->Log(0, "AçıkAkış: ekran kartı sürücüsü sıfırlandı (0x%08lx)", (unsigned long)p->device->GetDeviceRemovedReason());
	else
		p->frames_presented++;
	UpdateStatus(p);
}

static void RenderThread(aa_player *p)
{
	/* Pencere iş parçacığıyla aynı DPI kipi: yoksa GetClientRect ölçekli (küçük) boyut verir ve görüntü pencerenin
	 * yalnız bir kısmını kaplar (%125/%150 ekran ölçeğinde). */
	SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
	SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
	while(!p->stop)
	{
		AVFrame *next = nullptr;
		{
			std::unique_lock<std::mutex> lock(p->frame_mutex);
			p->frame_cv.wait_for(lock, std::chrono::milliseconds(250),
					[p] { return p->stop || p->pending || p->resize_pending || p->redraw; });
			if(p->stop)
				break;
			next = p->pending;
			p->pending = nullptr;
		}
		if(p->frame_latency)
			WaitForSingleObjectEx(p->frame_latency, 100, TRUE);
		/* Beklerken daha yeni kare geldiyse o çizilir (gecikme birikmesin). */
		{
			std::lock_guard<std::mutex> lock(p->frame_mutex);
			if(p->pending)
			{
				if(next)
					av_frame_free(&next);
				next = p->pending;
				p->pending = nullptr;
			}
		}
		bool fresh = next != nullptr;
		if(next)
		{
			if(p->current)
				av_frame_free(&p->current);
			p->current = next;
		}
		bool need = fresh || p->resize_pending || p->redraw.exchange(false);
		if(!need)
		{
			UpdateStatus(p);
			continue;
		}
		RenderFrame(p, p->current, fresh);
	}
	if(p->current)
		av_frame_free(&p->current);
}

/* ========================================================================== */
/* Çözücü                                                                     */
/* ========================================================================== */

static enum AVPixelFormat GetFormat(AVCodecContext *ctx, const enum AVPixelFormat *formats)
{
	aa_player *p = (aa_player *)ctx->opaque;
	bool want_hw = p && p->hw_device && p->Config().hw_decode;
	for(const enum AVPixelFormat *f = formats; *f != AV_PIX_FMT_NONE; f++)
	{
		if(*f == AV_PIX_FMT_D3D11 && want_hw)
		{
			p->decoder_kind = 1;
			return *f;
		}
	}
	for(const enum AVPixelFormat *f = formats; *f != AV_PIX_FMT_NONE; f++)
	{
		const AVPixFmtDescriptor *d = av_pix_fmt_desc_get(*f);
		if(d && !(d->flags & AV_PIX_FMT_FLAG_HWACCEL))
		{
			if(p)
			{
				p->decoder_kind = 2;
				if(want_hw)
					p->Log(1, "AçıkAkış: donanım çözme bu akışı açamadı; yazılım çözmeye geçildi");
			}
			return *f;
		}
	}
	return AV_PIX_FMT_NONE;
}

static void CloseDecoder(aa_player *p)
{
	avcodec_free_context(&p->codec);
	av_buffer_unref(&p->hw_device);
	av_packet_free(&p->packet);
	av_frame_free(&p->frame);
	sws_freeContext(p->sws);
	p->sws = nullptr;
	p->decoder_kind = 0;
}

static bool OpenDecoder(aa_player *p)
{
	CloseDecoder(p);
	const AVCodec *c = avcodec_find_decoder(p->stream_codec ? AV_CODEC_ID_HEVC : AV_CODEC_ID_H264);
	if(!c)
	{
		p->Log(0, "AçıkAkış: %s çözücüsü yok", p->stream_codec ? "H.265" : "H.264");
		return false;
	}
	p->codec = avcodec_alloc_context3(c);
	p->packet = av_packet_alloc();
	p->frame = av_frame_alloc();
	if(!p->codec || !p->packet || !p->frame)
		return false;
	p->codec->opaque = p;
	p->codec->get_format = GetFormat;
	p->codec->flags |= AV_CODEC_FLAG_LOW_DELAY;
	p->codec->flags2 |= AV_CODEC_FLAG2_FAST;
	bool hw = p->Config().hw_decode && p->device;
	if(hw)
	{
		p->hw_device = av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_D3D11VA);
		if(p->hw_device)
		{
			AVHWDeviceContext *dc = (AVHWDeviceContext *)p->hw_device->data;
			AVD3D11VADeviceContext *d3 = (AVD3D11VADeviceContext *)dc->hwctx;
			d3->device = p->device;
			p->device->AddRef();
			d3->device_context = p->context;
			p->context->AddRef();
			d3->lock = D3DLock;
			d3->unlock = D3DUnlock;
			d3->lock_ctx = p;
			if(av_hwdevice_ctx_init(p->hw_device) < 0)
			{
				av_buffer_unref(&p->hw_device);
				p->Log(1, "AçıkAkış: D3D11VA hazırlanamadı; yazılım çözme kullanılacak");
			}
		}
	}
	if(p->hw_device)
	{
		p->codec->hw_device_ctx = av_buffer_ref(p->hw_device);
		/* Çizim iş parçacığı iki kareyi tutabilir. */
		p->codec->extra_hw_frames = 4;
		p->codec->thread_count = 1;
	}
	else
	{
		p->codec->thread_type = FF_THREAD_SLICE;
		p->codec->thread_count = 0;
	}
	if(avcodec_open2(p->codec, c, nullptr) < 0)
	{
		p->Log(0, "AçıkAkış: çözücü açılamadı");
		CloseDecoder(p);
		return false;
	}
	p->decoder_kind = p->hw_device ? 1 : 2;
	p->Log(2, "AçıkAkış: %s çözücü hazır (%s)", p->stream_codec ? "H.265" : "H.264", p->hw_device ? "D3D11VA donanım" : "yazılım");
	return true;
}

static bool ConvertSoftware(aa_player *p, AVFrame *f)
{
	int w = f->width, h = f->height;
	if(w <= 0 || h <= 0)
		return false;
	int stride = FFALIGN(w * 4, 64);
	if((int)p->sw_bgra.size() != stride * h)
		p->sw_bgra.assign((size_t)stride * h, 0);
	p->sw_stride = stride;
	p->sws = sws_getCachedContext(p->sws, w, h, (AVPixelFormat)f->format, w, h, AV_PIX_FMT_BGRA, SWS_POINT, nullptr, nullptr, nullptr);
	if(!p->sws)
		return false;
	int space = f->colorspace == AVCOL_SPC_BT470BG || f->colorspace == AVCOL_SPC_SMPTE170M ? SWS_CS_ITU601 : SWS_CS_ITU709;
	int full = f->color_range == AVCOL_RANGE_JPEG;
	sws_setColorspaceDetails(p->sws, sws_getCoefficients(space), full, sws_getCoefficients(SWS_CS_ITU709), 1, 0, 1 << 16, 1 << 16);
	uint8_t *dst[4] = { p->sw_bgra.data(), nullptr, nullptr, nullptr };
	int dst_stride[4] = { stride, 0, 0, 0 };
	return sws_scale(p->sws, (const uint8_t *const *)f->data, f->linesize, 0, h, dst, dst_stride) == h;
}

/* ========================================================================== */
/* Ses (WASAPI)                                                               */
/* ========================================================================== */

static void AudioThread(aa_player *p)
{
	CoInitializeEx(nullptr, COINIT_MULTITHREADED);
	IMMDeviceEnumerator *enumerator = nullptr;
	CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator), (void **)&enumerator);
	HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	IAudioClient *client = nullptr;
	IAudioRenderClient *render = nullptr;
	UINT32 buffer_frames = 0;
	uint32_t channels = 2, rate = 48000;
	std::wstring device_id;
	uint64_t next_device_check = 0;
	bool primed = false;

	auto release = [&] {
		if(client)
			client->Stop();
		SafeRelease(render);
		SafeRelease(client);
		primed = false;
	};

	while(!p->stop)
	{
		if(!p->Config().audio)
		{
			release();
			std::unique_lock<std::mutex> lock(p->audio_mutex);
			p->audio_ring.clear();
			p->audio_cv.wait_for(lock, std::chrono::milliseconds(200));
			continue;
		}
		uint64_t now = NowUs();
		if(client && now > next_device_check)
		{
			/* Varsayılan ses aygıtı değiştiyse (kulaklık takıldı) yeniden açılır. */
			next_device_check = now + 2000000;
			IMMDevice *dev = nullptr;
			if(enumerator && SUCCEEDED(enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &dev)))
			{
				LPWSTR id = nullptr;
				if(SUCCEEDED(dev->GetId(&id)))
				{
					if(device_id != id)
						release();
					CoTaskMemFree(id);
				}
				dev->Release();
			}
		}
		if(p->audio_format_changed.exchange(false))
			release();
		if(!client)
		{
			{
				std::lock_guard<std::mutex> lock(p->audio_mutex);
				channels = p->audio_channels;
				rate = p->audio_rate;
			}
			IMMDevice *dev = nullptr;
			if(!enumerator || FAILED(enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &dev)))
			{
				std::this_thread::sleep_for(std::chrono::milliseconds(500));
				continue;
			}
			LPWSTR id = nullptr;
			if(SUCCEEDED(dev->GetId(&id)))
			{
				device_id = id;
				CoTaskMemFree(id);
			}
			HRESULT hr = dev->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, (void **)&client);
			dev->Release();
			if(SUCCEEDED(hr))
			{
				WAVEFORMATEX wf{};
				wf.wFormatTag = WAVE_FORMAT_PCM;
				wf.nChannels = (WORD)channels;
				wf.nSamplesPerSec = rate;
				wf.wBitsPerSample = 16;
				wf.nBlockAlign = (WORD)(channels * 2);
				wf.nAvgBytesPerSec = rate * wf.nBlockAlign;
				hr = client->Initialize(AUDCLNT_SHAREMODE_SHARED,
						AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
						400000 /* 40 ms */, 0, &wf, nullptr);
			}
			if(SUCCEEDED(hr))
				hr = client->SetEventHandle(event);
			if(SUCCEEDED(hr))
				hr = client->GetBufferSize(&buffer_frames);
			if(SUCCEEDED(hr))
				hr = client->GetService(__uuidof(IAudioRenderClient), (void **)&render);
			if(SUCCEEDED(hr))
				hr = client->Start();
			if(FAILED(hr))
			{
				p->Log(1, "AçıkAkış: ses aygıtı açılamadı (0x%08lx)", (unsigned long)hr);
				release();
				std::this_thread::sleep_for(std::chrono::milliseconds(1000));
				continue;
			}
			next_device_check = NowUs() + 2000000;
			p->Log(2, "AçıkAkış: ses açık (%u kanal, %u Hz)", channels, rate);
		}
		WaitForSingleObject(event, 50);
		UINT32 padding = 0;
		HRESULT hr = client->GetCurrentPadding(&padding);
		if(hr == AUDCLNT_E_DEVICE_INVALIDATED)
		{
			release();
			continue;
		}
		if(FAILED(hr))
			continue;
		UINT32 space = buffer_frames - padding;
		if(!space)
			continue;
		float volume = std::max(0, std::min(100, p->Config().volume)) / 100.0f;
		std::unique_lock<std::mutex> lock(p->audio_mutex);
		size_t available = p->audio_ring.size() / channels;
		size_t frames_per_10ms = rate / 100;
		/* Gecikme birikmesin: 120 ms'yi geçen ses atılır, 50 ms'ye inilir. */
		if(available > frames_per_10ms * 12)
		{
			size_t drop = (available - frames_per_10ms * 5) * channels;
			p->audio_ring.erase(p->audio_ring.begin(), p->audio_ring.begin() + (ptrdiff_t)drop);
			available = p->audio_ring.size() / channels;
		}
		/* Kopmadan sonra 30 ms birikmeden çalmaya başlanmaz (çıtırtı olmasın). */
		if(!primed)
		{
			if(available < frames_per_10ms * 3)
				continue;
			primed = true;
		}
		UINT32 frames = (UINT32)std::min<size_t>(space, available);
		if(!frames)
		{
			primed = false;
			continue;
		}
		BYTE *data = nullptr;
		if(FAILED(render->GetBuffer(frames, &data)))
			continue;
		int16_t *out = (int16_t *)data;
		size_t n = (size_t)frames * channels;
		for(size_t i = 0; i < n; i++)
		{
			float s = p->audio_ring.front() * volume;
			p->audio_ring.pop_front();
			out[i] = (int16_t)std::max(-32768.0f, std::min(32767.0f, s));
		}
		lock.unlock();
		render->ReleaseBuffer(frames, 0);
	}
	release();
	SafeRelease(enumerator);
	CloseHandle(event);
	CoUninitialize();
}

/* ========================================================================== */
/* Kol (SDL2)                                                                 */
/* ========================================================================== */

static Pad *FindPad(aa_player *p, SDL_JoystickID id)
{
	for(Pad *pad : p->pads)
		if(pad->id == id)
			return pad;
	return nullptr;
}

static void AnnounceControllers(aa_player *p)
{
	std::string names;
	for(Pad *pad : p->pads)
	{
		if(!names.empty())
			names += ", ";
		names += pad->name;
	}
	p->Event(AA_PLAYER_EVENT_CONTROLLER, (int)p->pads.size(), names.c_str());
	p->Log(2, "AçıkAkış: kollar: %s", names.empty() ? "yok" : names.c_str());
}

static void OpenPad(aa_player *p, SDL_JoystickID id)
{
	if(FindPad(p, id))
		return;
	SDL_Gamepad *gc = SDL_OpenGamepad(id);
	if(!gc)
		return;
	Pad *pad = new Pad();
	pad->controller = gc;
	pad->id = id;
	chiaki_controller_state_set_idle(&pad->state);
	chiaki_orientation_tracker_init(&pad->orientation);
	chiaki_accel_new_zero_set_inactive(&pad->accel_zero, false);
	chiaki_accel_new_zero_set_inactive(&pad->real_accel, true);
	SDL_GamepadType type = SDL_GetGamepadType(gc);
	pad->dualsense = type == SDL_GAMEPAD_TYPE_PS5;
	const char *name = SDL_GetGamepadName(gc);
	if(type == SDL_GAMEPAD_TYPE_PS5)
		pad->name = "DualSense";
	else if(type == SDL_GAMEPAD_TYPE_PS4)
		pad->name = "DualShock 4";
	else
		pad->name = name ? name : "Oyun kolu";
	SDL_JoystickConnectionState link = SDL_GetGamepadConnectionState(gc);
	if(link == SDL_JOYSTICK_CONNECTION_WIRED)
		pad->name += " (USB kablo)";
	else if(link == SDL_JOYSTICK_CONNECTION_WIRELESS)
		pad->name += " (Bluetooth)";
	if(SDL_GamepadHasSensor(gc, SDL_SENSOR_ACCEL))
		SDL_SetGamepadSensorEnabled(gc, SDL_SENSOR_ACCEL, true);
	if(SDL_GamepadHasSensor(gc, SDL_SENSOR_GYRO))
		SDL_SetGamepadSensorEnabled(gc, SDL_SENSOR_GYRO, true);
	p->pads.push_back(pad);
	AnnounceControllers(p);
}

static void ClosePad(aa_player *p, SDL_JoystickID id)
{
	for(auto it = p->pads.begin(); it != p->pads.end(); ++it)
	{
		if((*it)->id == id)
		{
			SDL_CloseGamepad((*it)->controller);
			delete *it;
			p->pads.erase(it);
			AnnounceControllers(p);
			return;
		}
	}
}

static uint32_t ButtonFor(Uint8 b)
{
	switch(b)
	{
		case SDL_GAMEPAD_BUTTON_SOUTH: return CHIAKI_CONTROLLER_BUTTON_CROSS;
		case SDL_GAMEPAD_BUTTON_EAST: return CHIAKI_CONTROLLER_BUTTON_MOON;
		case SDL_GAMEPAD_BUTTON_WEST: return CHIAKI_CONTROLLER_BUTTON_BOX;
		case SDL_GAMEPAD_BUTTON_NORTH: return CHIAKI_CONTROLLER_BUTTON_PYRAMID;
		case SDL_GAMEPAD_BUTTON_DPAD_LEFT: return CHIAKI_CONTROLLER_BUTTON_DPAD_LEFT;
		case SDL_GAMEPAD_BUTTON_DPAD_RIGHT: return CHIAKI_CONTROLLER_BUTTON_DPAD_RIGHT;
		case SDL_GAMEPAD_BUTTON_DPAD_UP: return CHIAKI_CONTROLLER_BUTTON_DPAD_UP;
		case SDL_GAMEPAD_BUTTON_DPAD_DOWN: return CHIAKI_CONTROLLER_BUTTON_DPAD_DOWN;
		case SDL_GAMEPAD_BUTTON_LEFT_SHOULDER: return CHIAKI_CONTROLLER_BUTTON_L1;
		case SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER: return CHIAKI_CONTROLLER_BUTTON_R1;
		case SDL_GAMEPAD_BUTTON_LEFT_STICK: return CHIAKI_CONTROLLER_BUTTON_L3;
		case SDL_GAMEPAD_BUTTON_RIGHT_STICK: return CHIAKI_CONTROLLER_BUTTON_R3;
		case SDL_GAMEPAD_BUTTON_START: return CHIAKI_CONTROLLER_BUTTON_OPTIONS;
		case SDL_GAMEPAD_BUTTON_BACK: return CHIAKI_CONTROLLER_BUTTON_SHARE;
		case SDL_GAMEPAD_BUTTON_GUIDE: return CHIAKI_CONTROLLER_BUTTON_PS;
		case SDL_GAMEPAD_BUTTON_TOUCHPAD: return CHIAKI_CONTROLLER_BUTTON_TOUCHPAD;
		/* DualSense'in mikrofon tuşu ve Edge kanatçıkları PS5'te karşılığı olmadığından gönderilmez. */
		default: return 0;
	}
}

static void SendCombinedState(aa_player *p);

/* Bırakılan tuşun (ya da gevşeyen tetiğin) basışı PS5'e henüz gitmediyse önce o gönderilir: basış hiç kaybolmaz. */
static bool PressNotSentYet(aa_player *p, uint32_t button)
{
	return p->last_sent_valid && !(p->last_sent.buttons & button);
}

/* Sensör raporu başına: kol verisi geç mi geldi (bağlantı), geç mi işlendi (uygulama)? */
static void NotePadLag(aa_player *p, Pad *pad, const SDL_Event &e)
{
	if(e.gsensor.sensor != SDL_SENSOR_ACCEL || e.gsensor.sensor_timestamp == 0)
		return;
	int link = pad->lag.Feed(e.gsensor.timestamp, e.gsensor.sensor_timestamp);
	uint64_t now = SDL_GetTicksNS();
	int app = now > e.gsensor.timestamp ? (int)((now - e.gsensor.timestamp) / 1000000) : 0;
	if(link > p->pad_link_lag_max)
		p->pad_link_lag_max = link;
	if(app > p->pad_app_lag_max)
		p->pad_app_lag_max = app;
	if(link < 150 && app < 150)
		return;
	if(link >= 150)
		p->pad_link_lag_count++;
	if(now - p->pad_lag_logged_ns < 5000000000ull)
		return;
	p->pad_lag_logged_ns = now;
	if(link >= app)
		p->Log(1, "AçıkAkış: kol verisi %d ms geç geldi: gecikme kolun bağlantısında (%s), uygulamada değil", link,
				pad->name.c_str());
	else
		p->Log(1, "AçıkAkış: kol verisi uygulamada %d ms bekledi (kol iş parçacığı takıldı)", app);
}

static void HandlePadEvent(aa_player *p, const SDL_Event &e)
{
	switch(e.type)
	{
		case SDL_EVENT_GAMEPAD_BUTTON_DOWN:
		case SDL_EVENT_GAMEPAD_BUTTON_UP:
		{
			Pad *pad = FindPad(p, e.gbutton.which);
			uint32_t b = ButtonFor(e.gbutton.button);
			if(pad && b)
			{
				if(e.type == SDL_EVENT_GAMEPAD_BUTTON_DOWN)
					pad->state.buttons |= b;
				else
				{
					if((pad->state.buttons & b) && PressNotSentYet(p, b))
					{
						SendCombinedState(p);
						p->rescued_presses++;
					}
					pad->state.buttons &= ~b;
				}
			}
			break;
		}
		case SDL_EVENT_GAMEPAD_AXIS_MOTION:
		{
			Pad *pad = FindPad(p, e.gaxis.which);
			if(!pad)
				break;
			switch(e.gaxis.axis)
			{
				case SDL_GAMEPAD_AXIS_LEFT_TRIGGER:
				case SDL_GAMEPAD_AXIS_RIGHT_TRIGGER:
				{
					bool left = e.gaxis.axis == SDL_GAMEPAD_AXIS_LEFT_TRIGGER;
					uint8_t &now = left ? pad->state.l2_state : pad->state.r2_state;
					uint8_t value = (uint8_t)(e.gaxis.value >> 7);
					uint8_t sent = left ? p->last_sent.l2_state : p->last_sent.r2_state;
					/* Tetik gevşiyor ama bastığı en derin nokta gönderilmedi: önce o gider (hızlı ateş / fren kaybolmaz). */
					if(value < now && p->last_sent_valid && sent < now)
					{
						SendCombinedState(p);
						p->rescued_presses++;
					}
					now = value;
					break;
				}
				case SDL_GAMEPAD_AXIS_LEFTX: pad->state.left_x = e.gaxis.value; break;
				case SDL_GAMEPAD_AXIS_LEFTY: pad->state.left_y = e.gaxis.value; break;
				case SDL_GAMEPAD_AXIS_RIGHTX: pad->state.right_x = e.gaxis.value; break;
				case SDL_GAMEPAD_AXIS_RIGHTY: pad->state.right_y = e.gaxis.value; break;
			}
			break;
		}
		case SDL_EVENT_GAMEPAD_TOUCHPAD_DOWN:
		case SDL_EVENT_GAMEPAD_TOUCHPAD_MOTION:
		case SDL_EVENT_GAMEPAD_TOUCHPAD_UP:
		{
			Pad *pad = FindPad(p, e.gtouchpad.which);
			if(!pad)
				break;
			auto key = std::make_pair((int)e.gtouchpad.touchpad, (int)e.gtouchpad.finger);
			auto it = pad->touches.find(key);
			uint16_t x = (uint16_t)(std::max(0.0f, std::min(1.0f, e.gtouchpad.x)) * kTouchpadMaxX);
			uint16_t y = (uint16_t)(std::max(0.0f, std::min(1.0f, e.gtouchpad.y)) * kTouchpadMaxY);
			if(e.type == SDL_EVENT_GAMEPAD_TOUCHPAD_DOWN)
			{
				if(it == pad->touches.end() && pad->touches.size() < CHIAKI_CONTROLLER_TOUCHES_MAX)
				{
					int8_t id = chiaki_controller_state_start_touch(&pad->state, x, y);
					if(id >= 0)
						pad->touches[key] = (uint8_t)id;
				}
			}
			else if(e.type == SDL_EVENT_GAMEPAD_TOUCHPAD_MOTION)
			{
				if(it != pad->touches.end())
					chiaki_controller_state_set_touch_pos(&pad->state, it->second, x, y);
			}
			else if(it != pad->touches.end())
			{
				chiaki_controller_state_stop_touch(&pad->state, it->second);
				pad->touches.erase(it);
			}
			break;
		}
		case SDL_EVENT_GAMEPAD_SENSOR_UPDATE:
		{
			Pad *pad = FindPad(p, e.gsensor.which);
			if(!pad)
				break;
			uint32_t ts = (uint32_t)(e.gsensor.sensor_timestamp / 1000u); /* ns -> µs */
			if(e.gsensor.sensor == SDL_SENSOR_ACCEL)
			{
				float ax = e.gsensor.data[0] / SDL_STANDARD_GRAVITY;
				float ay = e.gsensor.data[1] / SDL_STANDARD_GRAVITY;
				float az = e.gsensor.data[2] / SDL_STANDARD_GRAVITY;
				chiaki_accel_new_zero_set_active(&pad->real_accel, ax, ay, az, true);
				chiaki_orientation_tracker_update(&pad->orientation, pad->state.gyro_x, pad->state.gyro_y, pad->state.gyro_z,
						ax, ay, az, &pad->accel_zero, false, ts);
			}
			else if(e.gsensor.sensor == SDL_SENSOR_GYRO)
			{
				chiaki_orientation_tracker_update(&pad->orientation, e.gsensor.data[0], e.gsensor.data[1], e.gsensor.data[2],
						pad->state.accel_x, pad->state.accel_y, pad->state.accel_z, &pad->accel_zero, true, ts);
			}
			else
				break;
			pad->last_motion_ts = ts;
			chiaki_orientation_tracker_apply_to_controller_state(&pad->orientation, &pad->state);
			NotePadLag(p, pad, e);
			break;
		}
	}
}

/* Klavye (oyun penceresi öndeyken): kolu taklit eder. */
static void KeyboardState(aa_player *p, ChiakiControllerState *s);

/* Bütün kolların (ve klavyenin) birleşik durumu; değiştiyse PS5'e gider. Kol iş parçacığında çağrılır. */
static void SendCombinedState(aa_player *p)
{
	aa_player_config cfg = p->Config();
	ChiakiControllerState combined;
	chiaki_controller_state_set_idle(&combined);
	if(cfg.controller)
	{
		for(Pad *pad : p->pads)
		{
			ChiakiControllerState tmp = combined;
			chiaki_controller_state_or(&combined, &tmp, &pad->state);
		}
	}
	if(cfg.keyboard)
	{
		ChiakiControllerState kb, tmp = combined;
		KeyboardState(p, &kb);
		chiaki_controller_state_or(&combined, &tmp, &kb);
	}
	std::lock_guard<std::mutex> lock(p->session_mutex);
	if((p->session || p->test_sent) && (!p->last_sent_valid || !chiaki_controller_state_equals(&combined, &p->last_sent)))
	{
		if(p->session)
			chiaki_session_set_controller_state(p->session, &combined);
		else
			p->test_sent(combined);
		p->last_sent = combined;
		p->last_sent_valid = true;
	}
}

static void KeyboardState(aa_player *p, ChiakiControllerState *s)
{
	chiaki_controller_state_set_idle(s);
	if(!p->has_focus || !p->hwnd || GetForegroundWindow() != p->hwnd)
		return;
	auto down = [](int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; };
	struct { int vk; uint32_t button; } map[] = {
		{ VK_RETURN, CHIAKI_CONTROLLER_BUTTON_CROSS }, { VK_SPACE, CHIAKI_CONTROLLER_BUTTON_CROSS },
		{ VK_BACK, CHIAKI_CONTROLLER_BUTTON_MOON }, { 'R', CHIAKI_CONTROLLER_BUTTON_BOX }, { 'F', CHIAKI_CONTROLLER_BUTTON_PYRAMID },
		{ VK_UP, CHIAKI_CONTROLLER_BUTTON_DPAD_UP }, { VK_DOWN, CHIAKI_CONTROLLER_BUTTON_DPAD_DOWN },
		{ VK_LEFT, CHIAKI_CONTROLLER_BUTTON_DPAD_LEFT }, { VK_RIGHT, CHIAKI_CONTROLLER_BUTTON_DPAD_RIGHT },
		{ 'Q', CHIAKI_CONTROLLER_BUTTON_L1 }, { 'E', CHIAKI_CONTROLLER_BUTTON_R1 },
		{ VK_LSHIFT, CHIAKI_CONTROLLER_BUTTON_L3 }, { 'V', CHIAKI_CONTROLLER_BUTTON_R3 },
		{ VK_TAB, CHIAKI_CONTROLLER_BUTTON_OPTIONS }, { 'T', CHIAKI_CONTROLLER_BUTTON_SHARE },
		{ 'P', CHIAKI_CONTROLLER_BUTTON_PS }, { 'G', CHIAKI_CONTROLLER_BUTTON_TOUCHPAD },
	};
	for(auto &m : map)
		if(down(m.vk))
			s->buttons |= m.button;
	if(down('1'))
		s->l2_state = 255;
	if(down('3'))
		s->r2_state = 255;
	int lx = (down('D') ? 1 : 0) - (down('A') ? 1 : 0);
	int ly = (down('S') ? 1 : 0) - (down('W') ? 1 : 0);
	int rx = (down('L') ? 1 : 0) - (down('J') ? 1 : 0);
	int ry = (down('K') ? 1 : 0) - (down('I') ? 1 : 0);
	s->left_x = (int16_t)(lx * 32767);
	s->left_y = (int16_t)(ly * 32767);
	s->right_x = (int16_t)(rx * 32767);
	s->right_y = (int16_t)(ry * 32767);
}

static void InputThread(aa_player *p)
{
	SDL_SetMainReady();
	SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
	SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS5, "1");
	SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS4, "1");
	SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS5_PLAYER_LED, "1");
	/* DualSense/DualShock 4'ün geniş raporları: titreşim, ışık ve hareket sensörleri. */
	SDL_SetHint(SDL_HINT_JOYSTICK_ENHANCED_REPORTS, "1");
	SDL_SetHint(SDL_HINT_JOYSTICK_THREAD, "1");
	if(!SDL_Init(SDL_INIT_GAMEPAD | SDL_INIT_SENSOR | SDL_INIT_EVENTS))
	{
		p->Log(0, "AçıkAkış: kol desteği açılamadı: %s", SDL_GetError());
		return;
	}
	/* Takılı kollar için SDL3 açılışta SDL_EVENT_GAMEPAD_ADDED gönderir. */
	AnnounceControllers(p);

	while(!p->stop)
	{
		SDL_Event e;
		while(SDL_PollEvent(&e))
		{
			if(e.type == SDL_EVENT_GAMEPAD_ADDED)
				OpenPad(p, e.gdevice.which);
			else if(e.type == SDL_EVENT_GAMEPAD_REMOVED)
				ClosePad(p, e.gdevice.which);
			else
				HandlePadEvent(p, e);
		}
		std::vector<std::function<void()>> todo;
		{
			std::lock_guard<std::mutex> lock(p->command_mutex);
			todo.swap(p->commands);
		}
		for(auto &fn : todo)
			fn();
		if(p->motion_reset_requested.exchange(false))
		{
			for(Pad *pad : p->pads)
			{
				chiaki_accel_new_zero_set_active(&pad->accel_zero, pad->real_accel.accel_x, pad->real_accel.accel_y,
						pad->real_accel.accel_z, false);
				chiaki_orientation_tracker_init(&pad->orientation);
				chiaki_orientation_tracker_update(&pad->orientation, pad->state.gyro_x, pad->state.gyro_y, pad->state.gyro_z,
						pad->real_accel.accel_x, pad->real_accel.accel_y, pad->real_accel.accel_z, &pad->accel_zero, false,
						pad->last_motion_ts);
				chiaki_orientation_tracker_apply_to_controller_state(&pad->orientation, &pad->state);
			}
		}

		SendCombinedState(p);
		SDL_Delay(4);
	}
	for(Pad *pad : p->pads)
	{
		SDL_CloseGamepad(pad->controller);
		delete pad;
	}
	p->pads.clear();
	SDL_Quit();
}

static void PostCommand(aa_player *p, std::function<void()> fn)
{
	std::lock_guard<std::mutex> lock(p->command_mutex);
	p->commands.push_back(std::move(fn));
}

/* ========================================================================== */
/* C arayüzü                                                                  */
/* ========================================================================== */

extern "C" aa_player *aa_player_create(const aa_player_config *config, aa_player_event_cb event, aa_player_log_cb log, void *user)
{
	aa_player *p = new aa_player();
	if(config)
		p->cfg = *config;
	p->event_cb = event;
	p->log_cb = log;
	p->user = user;
	InitializeCriticalSection(&p->d3d_lock);
	chiaki_controller_state_set_idle(&p->last_sent);
	p->window_ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
	p->window_thread = std::thread(WindowThread, p);
	WaitForSingleObject(p->window_ready, 10000);
	if(!p->hwnd)
	{
		p->Log(0, "AçıkAkış: oyun penceresi açılamadı");
		aa_player_destroy(p);
		return nullptr;
	}
	if(!CreateDevice(p) || !CreateSwapchain(p))
	{
		aa_player_destroy(p);
		return nullptr;
	}
	p->render_thread = std::thread(RenderThread, p);
	p->audio_thread = std::thread(AudioThread, p);
	p->input_thread = std::thread(InputThread, p);
	if(p->cfg.fullscreen)
		PostMessageW(p->hwnd, AA_WM_FULLSCREEN, 1, 0);
	return p;
}

extern "C" void aa_player_destroy(aa_player *p)
{
	if(!p)
		return;
	aa_player_attach_session(p, nullptr);
	p->stop = true;
	p->frame_cv.notify_all();
	p->audio_cv.notify_all();
	if(p->render_thread.joinable())
		p->render_thread.join();
	if(p->audio_thread.joinable())
		p->audio_thread.join();
	if(p->input_thread.joinable())
		p->input_thread.join();
	{
		std::lock_guard<std::mutex> lock(p->decoder_mutex);
		CloseDecoder(p);
	}
	{
		std::lock_guard<std::mutex> lock(p->frame_mutex);
		if(p->pending)
			av_frame_free(&p->pending);
	}
	if(p->hwnd)
		PostMessageW(p->hwnd, AA_WM_QUIT, 0, 0);
	if(p->window_thread.joinable())
		p->window_thread.join();
	ClearInputViews(p);
	ReleaseVp(p->vp_out);
	ReleaseVp(p->vp_conv);
	ReleaseBackbuffer(p);
	SafeRelease(p->post_srv);
	SafeRelease(p->post_tex);
	SafeRelease(p->src_srv);
	SafeRelease(p->src_bgra);
	SafeRelease(p->staging);
	SafeRelease(p->vs);
	SafeRelease(p->ps);
	SafeRelease(p->cbuffer);
	SafeRelease(p->sampler);
	SafeRelease(p->swapchain);
	if(p->frame_latency)
		CloseHandle(p->frame_latency);
	SafeRelease(p->video_context1);
	SafeRelease(p->video_context);
	SafeRelease(p->video_device);
	if(p->context)
	{
		p->context->ClearState();
		p->context->Flush();
	}
	SafeRelease(p->context);
	SafeRelease(p->device);
	SafeRelease(p->factory);
	if(p->window_ready)
		CloseHandle(p->window_ready);
	DeleteCriticalSection(&p->d3d_lock);
	delete p;
}

extern "C" void aa_player_set_config(aa_player *p, const aa_player_config *config)
{
	if(!p || !config)
		return;
	bool fullscreen_changed;
	{
		std::lock_guard<std::mutex> lock(p->cfg_mutex);
		fullscreen_changed = p->cfg.fullscreen != config->fullscreen;
		bool hw_changed = p->cfg.hw_decode != config->hw_decode;
		p->cfg = *config;
		(void)hw_changed;
	}
	if(fullscreen_changed && p->hwnd)
		PostMessageW(p->hwnd, AA_WM_FULLSCREEN, config->fullscreen ? 1 : 0, 0);
	if(!config->show_stats && p->hwnd)
		PostMessageW(p->hwnd, AA_WM_TITLE, 0, (LPARAM)_wcsdup(p->base_title.c_str()));
	p->redraw = true;
	p->frame_cv.notify_all();
	p->audio_cv.notify_all();
}

extern "C" void aa_player_set_fullscreen(aa_player *p, int fullscreen)
{
	if(p && p->hwnd)
		PostMessageW(p->hwnd, AA_WM_FULLSCREEN, fullscreen ? 1 : 0, 0);
}

extern "C" void aa_player_show(aa_player *p, int show)
{
	if(p && p->hwnd)
		PostMessageW(p->hwnd, AA_WM_SHOW, show ? 1 : 0, 0);
}

extern "C" void aa_player_set_title(aa_player *p, const char *utf8_title)
{
	if(!p)
		return;
	p->base_title = Utf8ToWide(utf8_title && *utf8_title ? utf8_title : "AçıkAkış");
	if(p->hwnd)
		PostMessageW(p->hwnd, AA_WM_TITLE, 0, (LPARAM)_wcsdup(p->base_title.c_str()));
}

extern "C" int aa_player_begin_stream(aa_player *p, int codec, int width, int height, int fps, int bitrate_kbps)
{
	if(!p)
		return -1;
	std::lock_guard<std::mutex> lock(p->decoder_mutex);
	p->stream_codec = codec ? 1 : 0;
	p->stream_w = width;
	p->stream_h = height;
	p->stream_fps = fps;
	p->stream_bitrate = bitrate_kbps;
	p->sw_frame_ready = false;
	return OpenDecoder(p) ? 0 : -1;
}

extern "C" void aa_player_end_stream(aa_player *p)
{
	if(!p)
		return;
	{
		std::lock_guard<std::mutex> lock(p->frame_mutex);
		if(p->pending)
			av_frame_free(&p->pending);
	}
	std::lock_guard<std::mutex> lock(p->decoder_mutex);
	CloseDecoder(p);
	int link_lag = p->pad_link_lag_max.exchange(0), link_count = p->pad_link_lag_count.exchange(0);
	int app_lag = p->pad_app_lag_max.exchange(0);
	if(link_lag > 0 || app_lag > 0)
		p->Log(2, "AçıkAkış: kol gecikmesi bu oturumda: bağlantıda en çok %d ms (%d rapor 150 ms'den geç), uygulamada en çok %d ms",
				link_lag, link_count, app_lag);
	int rescued = p->rescued_presses.exchange(0);
	if(rescued > 0)
		p->Log(2, "AçıkAkış: kol: bu oturumda %d hızlı basış kaybolmadan PS5'e gönderildi", rescued);
}

extern "C" int aa_player_video_sample(aa_player *p, const uint8_t *buf, size_t size)
{
	if(!p || !buf || !size)
		return 0;
	std::lock_guard<std::mutex> lock(p->decoder_mutex);
	if(!p->codec)
		return -1;
	p->bytes_received += size;
	p->packet->data = (uint8_t *)buf;
	p->packet->size = (int)size;
	int r = avcodec_send_packet(p->codec, p->packet);
	if(r == AVERROR(EAGAIN))
	{
		while(avcodec_receive_frame(p->codec, p->frame) == 0)
			av_frame_unref(p->frame);
		r = avcodec_send_packet(p->codec, p->packet);
	}
	p->packet->data = nullptr;
	p->packet->size = 0;
	if(r < 0)
	{
		p->decode_errors++;
		return -1;
	}
	while(true)
	{
		r = avcodec_receive_frame(p->codec, p->frame);
		if(r != 0)
			break;
		p->frames_decoded++;
		if(p->frame->format != AV_PIX_FMT_D3D11)
		{
			/* Yazılım çözme: BGRA'ya çevrilir; çizim iş parçacığı dokuya yükler. */
			std::lock_guard<std::mutex> flock(p->frame_mutex);
			if(ConvertSoftware(p, p->frame))
				p->sw_frame_ready = true;
		}
		AVFrame *copy = av_frame_alloc();
		if(copy && av_frame_ref(copy, p->frame) == 0)
		{
			std::lock_guard<std::mutex> flock(p->frame_mutex);
			if(p->pending)
				av_frame_free(&p->pending);
			p->pending = copy;
		}
		else if(copy)
			av_frame_free(&copy);
		av_frame_unref(p->frame);
		p->frame_cv.notify_one();
	}
	return 0;
}

extern "C" void aa_player_set_frame_sink(aa_player *p, aa_player_frame_cb frame, void *user, int max_fps)
{
	if(!p)
		return;
	std::lock_guard<std::mutex> lock(p->sink_mutex);
	p->frame_cb = frame;
	p->frame_user = user;
	p->ocr_interval_us = max_fps > 0 ? 1000000ull / (uint64_t)max_fps : 0;
	p->ocr_last_us = 0;
}

extern "C" void aa_player_audio_format(aa_player *p, uint32_t channels, uint32_t rate)
{
	if(!p || !channels || !rate)
		return;
	std::lock_guard<std::mutex> lock(p->audio_mutex);
	if(channels != p->audio_channels || rate != p->audio_rate)
	{
		p->audio_channels = channels;
		p->audio_rate = rate;
		p->audio_ring.clear();
		p->audio_format_changed = true;
	}
}

extern "C" void aa_player_audio_frame(aa_player *p, const int16_t *buf, size_t samples_per_channel)
{
	if(!p || !buf || !samples_per_channel)
		return;
	std::lock_guard<std::mutex> lock(p->audio_mutex);
	size_t n = samples_per_channel * p->audio_channels;
	/* Ses aygıtı yoksa sınırsız birikmesin (en çok ~1 sn). */
	size_t cap = (size_t)p->audio_rate * p->audio_channels;
	if(p->audio_ring.size() + n > cap)
		p->audio_ring.erase(p->audio_ring.begin(), p->audio_ring.begin() + (ptrdiff_t)std::min(p->audio_ring.size(), p->audio_ring.size() + n - cap));
	p->audio_ring.insert(p->audio_ring.end(), buf, buf + n);
}

extern "C" void aa_player_attach_session(aa_player *p, ChiakiSession *session)
{
	if(!p)
		return;
	std::lock_guard<std::mutex> lock(p->session_mutex);
	p->session = session;
	p->last_sent_valid = false;
}

extern "C" void aa_player_rumble(aa_player *p, uint8_t left, uint8_t right)
{
	if(!p)
		return;
	PostCommand(p, [p, left, right] {
		for(Pad *pad : p->pads)
			SDL_RumbleGamepad(pad->controller, (Uint16)(left << 8), (Uint16)(right << 8), 5000);
	});
}

namespace {
typedef struct
{
	Uint8 ucEnableBits1;
	Uint8 ucEnableBits2;
	Uint8 ucRumbleRight;
	Uint8 ucRumbleLeft;
	Uint8 ucHeadphoneVolume;
	Uint8 ucSpeakerVolume;
	Uint8 ucMicrophoneVolume;
	Uint8 ucAudioEnableBits;
	Uint8 ucMicLightMode;
	Uint8 ucAudioMuteBits;
	Uint8 rgucRightTriggerEffect[11];
	Uint8 rgucLeftTriggerEffect[11];
	Uint8 rgucUnknown1[6];
	Uint8 ucEnableBits3;
	Uint8 rgucUnknown2[2];
	Uint8 ucLedAnim;
	Uint8 ucLedBrightness;
	Uint8 ucPadLights;
	Uint8 ucLedRed;
	Uint8 ucLedGreen;
	Uint8 ucLedBlue;
} DS5EffectsState; /* SDL2 testgamecontroller.c'den (zlib) */
}

extern "C" void aa_player_trigger_effects(aa_player *p, uint8_t type_left, const uint8_t *left, uint8_t type_right, const uint8_t *right)
{
	if(!p || !left || !right)
		return;
	std::vector<uint8_t> l(left, left + 10), r(right, right + 10);
	PostCommand(p, [p, type_left, type_right, l, r] {
		for(Pad *pad : p->pads)
		{
			if(!pad->dualsense)
				continue;
			DS5EffectsState s;
			memset(&s, 0, sizeof(s));
			s.ucEnableBits1 |= 0x04 | 0x08;
			s.rgucLeftTriggerEffect[0] = type_left;
			memcpy(s.rgucLeftTriggerEffect + 1, l.data(), 10);
			s.rgucRightTriggerEffect[0] = type_right;
			memcpy(s.rgucRightTriggerEffect + 1, r.data(), 10);
			SDL_SendGamepadEffect(pad->controller, &s, sizeof(s));
		}
	});
}

extern "C" void aa_player_led(aa_player *p, uint8_t r, uint8_t g, uint8_t b)
{
	if(!p)
		return;
	PostCommand(p, [p, r, g, b] {
		for(Pad *pad : p->pads)
			SDL_SetGamepadLED(pad->controller, r, g, b);
	});
}

extern "C" void aa_player_player_index(aa_player *p, uint8_t index)
{
	if(!p)
		return;
	PostCommand(p, [p, index] {
		for(Pad *pad : p->pads)
			SDL_SetGamepadPlayerIndex(pad->controller, index);
	});
}

extern "C" void aa_player_motion_reset(aa_player *p)
{
	if(p)
		p->motion_reset_requested = true;
}

extern "C" void aa_player_debug_snapshot(aa_player *p, const char *path)
{
	if(!p || !path)
		return;
	std::lock_guard<std::mutex> lock(p->snapshot_mutex);
	p->snapshot_path = path;
}

/* Yalnız testler: kol iş parçacığında hayali bir kolla X'e basıp bırakır; basış ve bırakış aynı turda gelir (iş parçacığı
 * takılmış gibi). PS5'e giden durumlardan biri X'i basılı gösteriyorsa 1, basış kaybolduysa 0, kol iş parçacığı yoksa -1.
 * trigger=1: aynı sınama R2 tetiğiyle. */
/* Yalnız testler: LagMeter'a sırayla (varış, kol saati) verir, en büyük gecikmeyi (ms) döndürür. */
extern "C" int aa_player_debug_lag_meter(const uint64_t *host_ns, const uint64_t *device_ns, int count)
{
	LagMeter meter;
	int worst = 0;
	for(int i = 0; i < count; i++)
		worst = std::max(worst, meter.Feed(host_ns[i], device_ns[i]));
	return worst;
}

extern "C" int aa_player_debug_quick_tap(aa_player *p, int trigger)
{
	if(!p)
		return -1;
	auto result = std::make_shared<std::promise<int>>();
	std::future<int> done = result->get_future();
	PostCommand(p, [p, trigger, result]() {
		Pad *fake = new Pad();
		fake->id = 0x7fff0001;
		chiaki_controller_state_set_idle(&fake->state);
		p->pads.push_back(fake);
		bool seen = false;
		{
			std::lock_guard<std::mutex> lock(p->session_mutex);
			p->test_sent = [&seen, trigger](const ChiakiControllerState &s) {
				if(trigger ? s.r2_state > 200 : (s.buttons & CHIAKI_CONTROLLER_BUTTON_CROSS) != 0)
					seen = true;
			};
		}
		SendCombinedState(p); /* boşta durum: last_sent geçerli olur */
		SDL_Event down{}, up{};
		if(trigger)
		{
			down.type = up.type = SDL_EVENT_GAMEPAD_AXIS_MOTION;
			down.gaxis.which = up.gaxis.which = fake->id;
			down.gaxis.axis = up.gaxis.axis = SDL_GAMEPAD_AXIS_RIGHT_TRIGGER;
			down.gaxis.value = 32767;
			up.gaxis.value = 0;
		}
		else
		{
			down.type = SDL_EVENT_GAMEPAD_BUTTON_DOWN;
			up.type = SDL_EVENT_GAMEPAD_BUTTON_UP;
			down.gbutton.which = up.gbutton.which = fake->id;
			down.gbutton.button = up.gbutton.button = SDL_GAMEPAD_BUTTON_SOUTH;
		}
		HandlePadEvent(p, down);
		HandlePadEvent(p, up);
		SendCombinedState(p); /* turun sonu: eskiden yalnız burada gönderilirdi */
		p->pads.erase(std::remove(p->pads.begin(), p->pads.end(), fake), p->pads.end());
		delete fake;
		{
			std::lock_guard<std::mutex> lock(p->session_mutex);
			p->test_sent = nullptr;
			p->last_sent_valid = false;
		}
		result->set_value(seen ? 1 : 0);
	});
	if(done.wait_for(std::chrono::seconds(5)) != std::future_status::ready)
		return -1;
	return done.get();
}

extern "C" int aa_player_debug_scaler(aa_player *p)
{
	return p ? p->scaler_kind.load() : -1;
}

extern "C" int aa_player_debug_decoder(aa_player *p)
{
	return p ? p->decoder_kind.load() : -1;
}

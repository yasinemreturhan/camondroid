// DirectShow virtual cameras "Telekadraj 1" and "Telekadraj 2" for Zoom, Discord, browsers and so on.
#include <initguid.h>
#include <dshow.h>
#include <dvdmedia.h>
#include <ks.h>
#include <ksmedia.h>
#include <ksproxy.h>
#include <atomic>
#include <mutex>
#include <new>
#include <thread>
#include <vector>
#include "telekadraj_shm.h"

static const int DEVICES = 2;
// {6B0E7A51-3C5D-4E0B-9D43-70C1F2A9E1x0}
static GUID device_id(int n) { return {0x6b0e7a51, 0x3c5d, 0x4e0b, {0x9d, 0x43, 0x70, 0xc1, 0xf2, 0xa9, 0xe1, (BYTE)(n * 16)}}; }

static HMODULE module;
static std::atomic<long> objects;

struct Format { bool yuy2; int w, h, fps; };
static const Format FORMATS[] = {
	{false, 1920, 1080, 30}, {false, 1920, 1080, 60}, {false, 1280, 720, 30}, {false, 1280, 720, 60}, {false, 640, 360, 30},
	{true, 1920, 1080, 30}, {true, 1280, 720, 30}, {true, 640, 360, 30},
};
static const int FORMAT_COUNT = _countof(FORMATS);
static size_t frame_bytes(const Format &f) { return (size_t)f.w * f.h * (f.yuy2 ? 4 : 3) / 2; }

static void free_type(AM_MEDIA_TYPE &mt)
{
	CoTaskMemFree(mt.pbFormat);
	if (mt.pUnk) mt.pUnk->Release();
	mt = {};
}

static HRESULT copy_type(AM_MEDIA_TYPE &to, const AM_MEDIA_TYPE &from)
{
	to = from;
	if (to.pUnk) to.pUnk->AddRef();
	if (from.cbFormat) {
		to.pbFormat = (BYTE *)CoTaskMemAlloc(from.cbFormat);
		if (!to.pbFormat) { to.cbFormat = 0; return E_OUTOFMEMORY; }
		memcpy(to.pbFormat, from.pbFormat, from.cbFormat);
	}
	return S_OK;
}

static HRESULT make_type(AM_MEDIA_TYPE &mt, const Format &f)
{
	mt = {};
	auto v = (VIDEOINFOHEADER *)CoTaskMemAlloc(sizeof(VIDEOINFOHEADER));
	if (!v) return E_OUTOFMEMORY;
	*v = {};
	v->AvgTimePerFrame = 10000000 / f.fps;
	v->bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
	v->bmiHeader.biWidth = f.w;
	v->bmiHeader.biHeight = f.h;
	v->bmiHeader.biPlanes = 1;
	v->bmiHeader.biBitCount = f.yuy2 ? 16 : 12;
	v->bmiHeader.biCompression = f.yuy2 ? MAKEFOURCC('Y', 'U', 'Y', '2') : MAKEFOURCC('N', 'V', '1', '2');
	v->bmiHeader.biSizeImage = (DWORD)frame_bytes(f);
	v->rcSource = v->rcTarget = {0, 0, f.w, f.h};
	v->dwBitRate = (DWORD)min((ULONGLONG)frame_bytes(f) * 8 * f.fps, (ULONGLONG)MAXDWORD);
	mt.majortype = MEDIATYPE_Video;
	mt.subtype = f.yuy2 ? MEDIASUBTYPE_YUY2 : MEDIASUBTYPE_NV12;
	mt.bFixedSizeSamples = TRUE;
	mt.lSampleSize = (ULONG)frame_bytes(f);
	mt.formattype = FORMAT_VideoInfo;
	mt.cbFormat = sizeof(VIDEOINFOHEADER);
	mt.pbFormat = (BYTE *)v;
	return S_OK;
}

static int find_format(const AM_MEDIA_TYPE *mt)
{
	if (!mt || mt->majortype != MEDIATYPE_Video || mt->formattype != FORMAT_VideoInfo || mt->cbFormat < sizeof(VIDEOINFOHEADER) || !mt->pbFormat) return -1;
	auto v = (const VIDEOINFOHEADER *)mt->pbFormat;
	int best = -1;
	for (int i = 0; i < FORMAT_COUNT; i++) {
		const Format &f = FORMATS[i];
		if (mt->subtype != (f.yuy2 ? MEDIASUBTYPE_YUY2 : MEDIASUBTYPE_NV12) || v->bmiHeader.biWidth != f.w || abs(v->bmiHeader.biHeight) != f.h) continue;
		if (best < 0 || (v->AvgTimePerFrame && v->AvgTimePerFrame < 250000 && f.fps == 60)) best = i;
	}
	return best;
}

// ---- picture -----------------------------------------------------------------------------------

static void fill(uint8_t *nv12, int w, int h, uint8_t y)
{
	memset(nv12, y, (size_t)w * h);
	memset(nv12 + (size_t)w * h, 128, (size_t)w * h / 2);
}

// Waiting picture: a lens on a dark background.
static void placeholder(uint8_t *d, int w, int h)
{
	fill(d, w, h, 28);
	int r = h / 8;
	for (int y = -r; y <= r; y++)
		for (int x = -r; x <= r; x++) {
			int q = (x * x + y * y) * 100 / (r * r);
			if (q <= 100 && q > 64) d[(size_t)(h / 2 + y) * w + w / 2 + x] = 150;
			else if (q < 14) d[(size_t)(h / 2 + y) * w + w / 2 + x] = 150;
		}
}

static void scale_plane(const uint8_t *s, int sw, int sh, uint8_t *d, int dstride, int dw, int dh, int px)
{
	std::vector<int> xs(dw), fx(dw);
	for (int x = 0; x < dw; x++) {
		int p = max(0, (int)(((2LL * x + 1) * sw * 128) / dw - 128));
		xs[x] = min(p >> 8, sw - 1);
		fx[x] = p & 255;
	}
	for (int y = 0; y < dh; y++) {
		int p = max(0, (int)(((2LL * y + 1) * sh * 128) / dh - 128)), y0 = min(p >> 8, sh - 1), y1 = min(y0 + 1, sh - 1), fy = p & 255;
		const uint8_t *a = s + (size_t)y0 * sw * px, *b = s + (size_t)y1 * sw * px;
		uint8_t *o = d + (size_t)y * dstride;
		for (int x = 0; x < dw; x++) {
			int l = xs[x] * px, r = min(xs[x] + 1, sw - 1) * px, f = fx[x];
			for (int c = 0; c < px; c++)
				*o++ = (uint8_t)(((a[l + c] * (256 - f) + a[r + c] * f) * (256 - fy) + (b[l + c] * (256 - f) + b[r + c] * f) * fy) >> 16);
		}
	}
}

static void letterbox(const uint8_t *s, int sw, int sh, uint8_t *d, int dw, int dh)
{
	if (sw == dw && sh == dh) { memcpy(d, s, (size_t)sw * sh * 3 / 2); return; }
	int w = dw, h = (int)((int64_t)dw * sh / sw);
	if (h > dh) { h = dh; w = (int)((int64_t)dh * sw / sh); }
	w &= ~1;
	h &= ~1;
	int x = ((dw - w) / 2) & ~1, y = ((dh - h) / 2) & ~1;
	if (w != dw || h != dh) fill(d, dw, dh, 16);
	scale_plane(s, sw, sh, d + (size_t)y * dw + x, dw, w, h, 1);
	scale_plane(s + (size_t)sw * sh, sw / 2, sh / 2, d + (size_t)dw * dh + (size_t)(y / 2) * dw + x, dw, w / 2, h / 2, 2);
}

static void to_yuy2(const uint8_t *s, uint8_t *d, int w, int h)
{
	for (int y = 0; y < h; y++) {
		const uint8_t *l = s + (size_t)y * w, *c = s + (size_t)w * h + (size_t)(y / 2) * w;
		for (int x = 0; x < w; x += 2, d += 4) { d[0] = l[x]; d[1] = c[x]; d[2] = l[x + 1]; d[3] = c[x + 1]; }
	}
}

// ---- COM objects -------------------------------------------------------------------------------

class Filter;

class Pin final : public IPin, public IAMStreamConfig, public IKsPropertySet {
public:
	Pin(Filter *f, int camera) : filter(f), camera(camera) {}
	~Pin() { release(); }

	STDMETHODIMP QueryInterface(REFIID id, void **out) override;
	STDMETHODIMP_(ULONG) AddRef() override;
	STDMETHODIMP_(ULONG) Release() override;

	STDMETHODIMP Connect(IPin *to, const AM_MEDIA_TYPE *mt) override
	{
		if (!to) return E_POINTER;
		std::lock_guard<std::recursive_mutex> l(lock);
		if (peer) return VFW_E_ALREADY_CONNECTED;
		if (running) return VFW_E_NOT_STOPPED;
		int wanted = -1;
		if (mt && mt->formattype != GUID_NULL && (wanted = find_format(mt)) < 0) return VFW_E_TYPE_NOT_ACCEPTED;
		HRESULT hr = VFW_E_NO_ACCEPTABLE_TYPES;
		for (int i = 0; i < FORMAT_COUNT; i++) {
			if (wanted >= 0 ? i != wanted : (fixed && i != format)) continue;
			if (mt && mt->subtype != GUID_NULL && mt->subtype != (FORMATS[i].yuy2 ? MEDIASUBTYPE_YUY2 : MEDIASUBTYPE_NV12)) continue;
			if (SUCCEEDED(try_connect(to, i))) return S_OK;
		}
		return hr;
	}
	STDMETHODIMP ReceiveConnection(IPin *, const AM_MEDIA_TYPE *) override { return E_UNEXPECTED; }
	STDMETHODIMP Disconnect() override
	{
		std::lock_guard<std::recursive_mutex> l(lock);
		if (running) return VFW_E_NOT_STOPPED;
		if (!peer) return S_FALSE;
		release();
		return S_OK;
	}
	STDMETHODIMP ConnectedTo(IPin **p) override
	{
		if (!p) return E_POINTER;
		std::lock_guard<std::recursive_mutex> l(lock);
		*p = peer;
		if (!peer) return VFW_E_NOT_CONNECTED;
		peer->AddRef();
		return S_OK;
	}
	STDMETHODIMP ConnectionMediaType(AM_MEDIA_TYPE *mt) override
	{
		if (!mt) return E_POINTER;
		std::lock_guard<std::recursive_mutex> l(lock);
		if (!peer) { *mt = {}; return VFW_E_NOT_CONNECTED; }
		return make_type(*mt, FORMATS[format]);
	}
	STDMETHODIMP QueryPinInfo(PIN_INFO *i) override;
	STDMETHODIMP QueryDirection(PIN_DIRECTION *d) override { if (!d) return E_POINTER; *d = PINDIR_OUTPUT; return S_OK; }
	STDMETHODIMP QueryId(LPWSTR *id) override
	{
		if (!id) return E_POINTER;
		*id = (LPWSTR)CoTaskMemAlloc(16);
		if (!*id) return E_OUTOFMEMORY;
		wcscpy_s(*id, 8, L"Capture");
		return S_OK;
	}
	STDMETHODIMP QueryAccept(const AM_MEDIA_TYPE *mt) override { return find_format(mt) >= 0 ? S_OK : S_FALSE; }
	STDMETHODIMP EnumMediaTypes(IEnumMediaTypes **e) override;
	STDMETHODIMP QueryInternalConnections(IPin **, ULONG *) override { return E_NOTIMPL; }
	STDMETHODIMP EndOfStream() override { return E_UNEXPECTED; }
	STDMETHODIMP BeginFlush() override { return E_UNEXPECTED; }
	STDMETHODIMP EndFlush() override { return E_UNEXPECTED; }
	STDMETHODIMP NewSegment(REFERENCE_TIME, REFERENCE_TIME, double) override { return S_OK; }

	STDMETHODIMP SetFormat(AM_MEDIA_TYPE *mt) override
	{
		std::lock_guard<std::recursive_mutex> l(lock);
		if (running) return VFW_E_NOT_STOPPED;
		if (!mt) { fixed = false; return S_OK; }
		int f = find_format(mt);
		if (f < 0) return VFW_E_INVALIDMEDIATYPE;
		if (peer && f != format) {
			IPin *to = peer;
			int old = format;
			to->AddRef();
			to->Disconnect();
			release();
			HRESULT hr = try_connect(to, f);
			if (FAILED(hr)) try_connect(to, old);
			to->Release();
			if (FAILED(hr)) return VFW_E_INVALIDMEDIATYPE;
		}
		format = f;
		fixed = true;
		return S_OK;
	}
	STDMETHODIMP GetFormat(AM_MEDIA_TYPE **mt) override
	{
		if (!mt) return E_POINTER;
		*mt = (AM_MEDIA_TYPE *)CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE));
		return *mt ? make_type(**mt, FORMATS[format]) : E_OUTOFMEMORY;
	}
	STDMETHODIMP GetNumberOfCapabilities(int *n, int *size) override
	{
		if (!n || !size) return E_POINTER;
		*n = FORMAT_COUNT;
		*size = sizeof(VIDEO_STREAM_CONFIG_CAPS);
		return S_OK;
	}
	STDMETHODIMP GetStreamCaps(int i, AM_MEDIA_TYPE **mt, BYTE *out) override
	{
		if (!mt || !out) return E_POINTER;
		if (i < 0) return E_INVALIDARG;
		if (i >= FORMAT_COUNT) return S_FALSE;
		const Format &f = FORMATS[i];
		*mt = (AM_MEDIA_TYPE *)CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE));
		if (!*mt) return E_OUTOFMEMORY;
		auto c = (VIDEO_STREAM_CONFIG_CAPS *)out;
		*c = {};
		c->guid = FORMAT_VideoInfo;
		c->InputSize = c->MinCroppingSize = c->MaxCroppingSize = c->MinOutputSize = c->MaxOutputSize = {f.w, f.h};
		c->CropGranularityX = c->CropGranularityY = c->CropAlignX = c->CropAlignY = 1;
		c->OutputGranularityX = c->OutputGranularityY = 1;
		c->MinFrameInterval = c->MaxFrameInterval = 10000000 / f.fps;
		c->MinBitsPerSecond = c->MaxBitsPerSecond = (LONG)min((ULONGLONG)frame_bytes(f) * 8 * f.fps, (ULONGLONG)MAXLONG);
		return make_type(**mt, f);
	}

	STDMETHODIMP Set(REFGUID, DWORD, void *, DWORD, void *, DWORD) override { return E_NOTIMPL; }
	STDMETHODIMP Get(REFGUID set, DWORD id, void *, DWORD, void *data, DWORD size, DWORD *got) override
	{
		if (set != AMPROPSETID_Pin) return E_PROP_SET_UNSUPPORTED;
		if (id != AMPROPERTY_PIN_CATEGORY) return E_PROP_ID_UNSUPPORTED;
		if (got) *got = sizeof(GUID);
		if (!data) return got ? S_OK : E_POINTER;
		if (size < sizeof(GUID)) return E_UNEXPECTED;
		*(GUID *)data = PIN_CATEGORY_CAPTURE;
		return S_OK;
	}
	STDMETHODIMP QuerySupported(REFGUID set, DWORD id, DWORD *support) override
	{
		if (set != AMPROPSETID_Pin) return E_PROP_SET_UNSUPPORTED;
		if (id != AMPROPERTY_PIN_CATEGORY) return E_PROP_ID_UNSUPPORTED;
		if (support) *support = KSPROPERTY_SUPPORT_GET;
		return S_OK;
	}

	HRESULT start()
	{
		std::lock_guard<std::recursive_mutex> l(lock);
		if (running || !peer) return S_OK;
		HRESULT hr = allocator->Commit();
		if (FAILED(hr)) return hr;
		running = true;
		thread = std::thread([this] { run(); });
		return S_OK;
	}
	void stop()
	{
		std::lock_guard<std::recursive_mutex> l(lock);
		if (!running) return;
		running = false;
		allocator->Decommit();
		thread.join();
	}

private:
	HRESULT try_connect(IPin *to, int f)
	{
		AM_MEDIA_TYPE mt;
		HRESULT hr = make_type(mt, FORMATS[f]);
		if (FAILED(hr)) return hr;
		int previous = format;
		format = f;
		peer = to;
		peer->AddRef();
		hr = to->ReceiveConnection(this, &mt);
		free_type(mt);
		if (SUCCEEDED(hr)) {
			hr = to->QueryInterface(IID_PPV_ARGS(&input));
			if (SUCCEEDED(hr)) hr = choose_allocator();
			if (FAILED(hr)) to->Disconnect();
		}
		if (FAILED(hr)) { release(); format = previous; }
		return hr;
	}

	HRESULT choose_allocator()
	{
		ALLOCATOR_PROPERTIES want = {}, got = {};
		input->GetAllocatorRequirements(&want);
		want.cBuffers = max(want.cBuffers, 2L);
		want.cbBuffer = max(want.cbBuffer, (long)frame_bytes(FORMATS[format]));
		want.cbAlign = max(want.cbAlign, 1L);
		for (int own = 0; own < 2; own++) {
			HRESULT hr = own ? CoCreateInstance(CLSID_MemoryAllocator, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&allocator)) : input->GetAllocator(&allocator);
			if (SUCCEEDED(hr)) hr = allocator->SetProperties(&want, &got);
			if (SUCCEEDED(hr) && got.cbBuffer < (long)frame_bytes(FORMATS[format])) hr = E_FAIL;
			if (SUCCEEDED(hr)) hr = input->NotifyAllocator(allocator, FALSE);
			if (SUCCEEDED(hr)) return S_OK;
			if (allocator) allocator->Release();
			allocator = nullptr;
		}
		return VFW_E_NO_ALLOCATOR;
	}

	void release()
	{
		if (allocator) allocator->Release();
		if (input) input->Release();
		if (peer) peer->Release();
		allocator = nullptr;
		input = nullptr;
		peer = nullptr;
	}

	void run();

	Filter *filter;
	int camera;
	std::recursive_mutex lock;
	IPin *peer = nullptr;
	IMemInputPin *input = nullptr;
	IMemAllocator *allocator = nullptr;
	int format = 0;
	bool fixed = false;
	std::atomic<bool> running{false};
	std::thread thread;
};

class Filter final : public IBaseFilter, public IAMFilterMiscFlags {
public:
	explicit Filter(int n) : camera(n), pin(this, n) { objects++; wsprintfW(name, L"Telekadraj %d", n); }
	~Filter() { pin.stop(); if (clock) clock->Release(); objects--; }

	STDMETHODIMP QueryInterface(REFIID id, void **out) override
	{
		if (!out) return E_POINTER;
		if (id == IID_IUnknown || id == IID_IPersist || id == IID_IMediaFilter || id == IID_IBaseFilter) *out = static_cast<IBaseFilter *>(this);
		else if (id == IID_IAMFilterMiscFlags) *out = static_cast<IAMFilterMiscFlags *>(this);
		else { *out = nullptr; return E_NOINTERFACE; }
		AddRef();
		return S_OK;
	}
	STDMETHODIMP_(ULONG) AddRef() override { return ++refs; }
	STDMETHODIMP_(ULONG) Release() override { ULONG n = --refs; if (!n) delete this; return n; }
	STDMETHODIMP_(ULONG) GetMiscFlags() override { return AM_FILTER_MISC_FLAGS_IS_SOURCE; }

	STDMETHODIMP GetClassID(CLSID *id) override { if (!id) return E_POINTER; *id = device_id(camera); return S_OK; }
	STDMETHODIMP Stop() override { state = State_Stopped; pin.stop(); return S_OK; }
	STDMETHODIMP Pause() override
	{
		state = State_Paused;
		return pin.start();
	}
	STDMETHODIMP Run(REFERENCE_TIME t) override
	{
		start_time = t;
		HRESULT hr = pin.start();
		if (SUCCEEDED(hr)) state = State_Running;
		return hr;
	}
	STDMETHODIMP GetState(DWORD, FILTER_STATE *s) override
	{
		if (!s) return E_POINTER;
		*s = state;
		return state == State_Paused ? VFW_S_CANT_CUE : S_OK;
	}
	STDMETHODIMP SetSyncSource(IReferenceClock *c) override
	{
		std::lock_guard<std::mutex> l(clock_lock);
		if (c) c->AddRef();
		if (clock) clock->Release();
		clock = c;
		return S_OK;
	}
	STDMETHODIMP GetSyncSource(IReferenceClock **c) override
	{
		if (!c) return E_POINTER;
		std::lock_guard<std::mutex> l(clock_lock);
		if ((*c = clock)) clock->AddRef();
		return S_OK;
	}
	STDMETHODIMP EnumPins(IEnumPins **e) override;
	STDMETHODIMP FindPin(LPCWSTR id, IPin **p) override
	{
		if (!p) return E_POINTER;
		*p = nullptr;
		if (!id || wcscmp(id, L"Capture")) return VFW_E_NOT_FOUND;
		*p = &pin;
		pin.AddRef();
		return S_OK;
	}
	STDMETHODIMP QueryFilterInfo(FILTER_INFO *i) override
	{
		if (!i) return E_POINTER;
		wcscpy_s(i->achName, name);
		if ((i->pGraph = graph)) graph->AddRef();
		return S_OK;
	}
	STDMETHODIMP JoinFilterGraph(IFilterGraph *g, LPCWSTR n) override
	{
		graph = g; // not counted: the graph owns the filter
		if (n) wcsncpy_s(name, n, _TRUNCATE);
		return S_OK;
	}
	STDMETHODIMP QueryVendorInfo(LPWSTR *) override { return E_NOTIMPL; }

	REFERENCE_TIME stream_time()
	{
		std::lock_guard<std::mutex> l(clock_lock);
		REFERENCE_TIME now = 0;
		if (clock) clock->GetTime(&now);
		return clock ? now - start_time : -1;
	}

	const int camera;
	std::atomic<FILTER_STATE> state{State_Stopped};
	Pin pin;

private:
	std::atomic<ULONG> refs{1};
	std::mutex clock_lock;
	IReferenceClock *clock = nullptr;
	std::atomic<REFERENCE_TIME> start_time{0};
	IFilterGraph *graph = nullptr;
	wchar_t name[128];
};

template <class I, REFIID IFACE, class Item, int COUNT, HRESULT (*GET)(Filter *, int, Item *)>
class Enum final : public I {
public:
	Enum(Filter *f, int at) : filter(f), at(at) { filter->AddRef(); }
	~Enum() { filter->Release(); }
	STDMETHODIMP QueryInterface(REFIID id, void **out) override
	{
		if (!out) return E_POINTER;
		*out = nullptr;
		if (id != IID_IUnknown && id != IFACE) return E_NOINTERFACE;
		*out = this;
		AddRef();
		return S_OK;
	}
	STDMETHODIMP_(ULONG) AddRef() override { return ++refs; }
	STDMETHODIMP_(ULONG) Release() override { ULONG n = --refs; if (!n) delete this; return n; }
	STDMETHODIMP Next(ULONG n, Item *out, ULONG *got) override
	{
		if (!out || (n > 1 && !got)) return E_POINTER;
		ULONG k = 0;
		for (; k < n && at < COUNT; k++, at++) { HRESULT hr = GET(filter, at, &out[k]); if (FAILED(hr)) return hr; }
		if (got) *got = k;
		return k == n ? S_OK : S_FALSE;
	}
	STDMETHODIMP Skip(ULONG n) override { at = (int)min((ULONG)COUNT, at + n); return at < COUNT ? S_OK : S_FALSE; }
	STDMETHODIMP Reset() override { at = 0; return S_OK; }
	STDMETHODIMP Clone(I **out) override { if (!out) return E_POINTER; *out = new (std::nothrow) Enum(filter, at); return *out ? S_OK : E_OUTOFMEMORY; }

private:
	std::atomic<ULONG> refs{1};
	Filter *filter;
	int at;
};

static HRESULT get_pin(Filter *f, int, IPin **out) { *out = &f->pin; f->pin.AddRef(); return S_OK; }
static HRESULT get_type(Filter *, int i, AM_MEDIA_TYPE **out)
{
	*out = (AM_MEDIA_TYPE *)CoTaskMemAlloc(sizeof(AM_MEDIA_TYPE));
	return *out ? make_type(**out, FORMATS[i]) : E_OUTOFMEMORY;
}

STDMETHODIMP Filter::EnumPins(IEnumPins **e)
{
	if (!e) return E_POINTER;
	*e = new (std::nothrow) Enum<IEnumPins, IID_IEnumPins, IPin *, 1, get_pin>(this, 0);
	return *e ? S_OK : E_OUTOFMEMORY;
}
STDMETHODIMP Pin::EnumMediaTypes(IEnumMediaTypes **e)
{
	if (!e) return E_POINTER;
	*e = new (std::nothrow) Enum<IEnumMediaTypes, IID_IEnumMediaTypes, AM_MEDIA_TYPE *, FORMAT_COUNT, get_type>(filter, 0);
	return *e ? S_OK : E_OUTOFMEMORY;
}
STDMETHODIMP Pin::QueryInterface(REFIID id, void **out)
{
	if (!out) return E_POINTER;
	if (id == IID_IUnknown || id == IID_IPin) *out = static_cast<IPin *>(this);
	else if (id == IID_IAMStreamConfig) *out = static_cast<IAMStreamConfig *>(this);
	else if (id == IID_IKsPropertySet) *out = static_cast<IKsPropertySet *>(this);
	else { *out = nullptr; return E_NOINTERFACE; }
	AddRef();
	return S_OK;
}
STDMETHODIMP_(ULONG) Pin::AddRef() { return filter->AddRef(); }
STDMETHODIMP_(ULONG) Pin::Release() { return filter->Release(); }
STDMETHODIMP Pin::QueryPinInfo(PIN_INFO *i)
{
	if (!i) return E_POINTER;
	i->pFilter = filter;
	filter->AddRef();
	i->dir = PINDIR_OUTPUT;
	wcscpy_s(i->achName, L"Capture");
	return S_OK;
}

void Pin::run()
{
	CoInitializeEx(nullptr, COINIT_MULTITHREADED);
	const Format f = FORMATS[format];
	const ULONGLONG interval = 1000 / f.fps;
	std::vector<uint8_t> source(PC_FRAME_BYTES), picture((size_t)f.w * f.h * 3 / 2);
	placeholder(picture.data(), f.w, f.h);
	pc_reader_t reader = {};
	reader.camera = camera;
	LONG64 last = 0;
	bool live = false, first = true;
	ULONGLONG sent = 0;
	REFERENCE_TIME previous = -1;
	HANDLE timer = CreateWaitableTimerExW(nullptr, nullptr, 2 /* high resolution */, TIMER_ALL_ACCESS);

	while (running) {
		LARGE_INTEGER due;
		due.QuadPart = -10000;
		if (timer && SetWaitableTimer(timer, &due, 0, nullptr, nullptr, FALSE)) WaitForSingleObject(timer, 20);
		else Sleep(1);
		if (filter->state != State_Running) continue;

		ULONGLONG now = GetTickCount64();
		bool fresh = false;
		// A 60 fps phone feeding a 30 fps application: skip every other frame.
		if (now - sent + 12 >= interval) {
			pc_frame_t info;
			if (pc_live(&reader)) {
				if (pc_read(&reader, &last, source.data(), &info)) {
					letterbox(source.data(), info.width, info.height, picture.data(), f.w, f.h);
					fresh = live = true;
				}
			} else {
				pc_close(&reader);
				last = 0;
				if (live) placeholder(picture.data(), f.w, f.h);
				live = false;
			}
		}
		// Repeat the last picture so applications never see a stalled camera.
		if (!fresh && now - sent < (live ? 100 : interval)) continue;
		sent = now;

		IMediaSample *s = nullptr;
		if (FAILED(allocator->GetBuffer(&s, nullptr, nullptr, 0))) { if (running) Sleep(5); continue; }
		BYTE *d = nullptr;
		if (SUCCEEDED(s->GetPointer(&d)) && s->GetSize() >= (long)frame_bytes(f)) {
			if (f.yuy2) to_yuy2(picture.data(), d, f.w, f.h);
			else memcpy(d, picture.data(), picture.size());
			s->SetActualDataLength((long)frame_bytes(f));
			REFERENCE_TIME t = filter->stream_time();
			if (t >= 0) {
				if (t <= previous) t = previous + 1;
				previous = t;
				REFERENCE_TIME end = t + 10000000 / f.fps;
				s->SetTime(&t, &end);
			}
			s->SetSyncPoint(TRUE);
			s->SetDiscontinuity(first);
			first = false;
			input->Receive(s);
		}
		s->Release();
	}
	if (timer) CloseHandle(timer);
	pc_close(&reader);
	CoUninitialize();
}

// ---- DLL ---------------------------------------------------------------------------------------

class Factory final : public IClassFactory {
public:
	explicit Factory(int n) : camera(n) { objects++; }
	~Factory() { objects--; }
	STDMETHODIMP QueryInterface(REFIID id, void **out) override
	{
		if (!out) return E_POINTER;
		*out = nullptr;
		if (id != IID_IUnknown && id != IID_IClassFactory) return E_NOINTERFACE;
		*out = this;
		AddRef();
		return S_OK;
	}
	STDMETHODIMP_(ULONG) AddRef() override { return ++refs; }
	STDMETHODIMP_(ULONG) Release() override { ULONG n = --refs; if (!n) delete this; return n; }
	STDMETHODIMP CreateInstance(IUnknown *outer, REFIID id, void **out) override
	{
		if (!out) return E_POINTER;
		*out = nullptr;
		if (outer) return CLASS_E_NOAGGREGATION;
		auto f = new (std::nothrow) Filter(camera);
		if (!f) return E_OUTOFMEMORY;
		HRESULT hr = f->QueryInterface(id, out);
		f->Release();
		return hr;
	}
	STDMETHODIMP LockServer(BOOL lock) override { objects += lock ? 1 : -1; return S_OK; }

private:
	std::atomic<ULONG> refs{1};
	int camera;
};

STDAPI DllGetClassObject(REFCLSID id, REFIID iid, void **out)
{
	for (int n = 1; n <= DEVICES; n++)
		if (id == device_id(n)) {
			auto f = new (std::nothrow) Factory(n);
			if (!f) return E_OUTOFMEMORY;
			HRESULT hr = f->QueryInterface(iid, out);
			f->Release();
			return hr;
		}
	return CLASS_E_CLASSNOTAVAILABLE;
}
STDAPI DllCanUnloadNow() { return objects == 0 ? S_OK : S_FALSE; }

static HRESULT registration(bool add)
{
	HRESULT init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED), hr = S_OK;
	IFilterMapper2 *mapper = nullptr;
	hr = CoCreateInstance(CLSID_FilterMapper2, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&mapper));
	wchar_t path[MAX_PATH];
	GetModuleFileNameW(module, path, MAX_PATH);
	for (int n = 1; n <= DEVICES && SUCCEEDED(hr); n++) {
		GUID id = device_id(n);
		wchar_t guid[40], key[80], name[16];
		StringFromGUID2(id, guid, 40);
		wsprintfW(key, L"CLSID\\%s", guid);
		wsprintfW(name, L"Telekadraj %d", n);
		mapper->UnregisterFilter(&CLSID_VideoInputDeviceCategory, nullptr, id);
		RegDeleteTreeW(HKEY_CLASSES_ROOT, key);
		if (!add) continue;
		HKEY k, sub;
		LSTATUS e = RegCreateKeyExW(HKEY_CLASSES_ROOT, key, 0, nullptr, 0, KEY_WRITE, nullptr, &k, nullptr);
		if (e) { hr = HRESULT_FROM_WIN32(e); break; }
		RegSetValueExW(k, nullptr, 0, REG_SZ, (BYTE *)name, (DWORD)(wcslen(name) + 1) * 2);
		e = RegCreateKeyExW(k, L"InprocServer32", 0, nullptr, 0, KEY_WRITE, nullptr, &sub, nullptr);
		if (!e) {
			RegSetValueExW(sub, nullptr, 0, REG_SZ, (BYTE *)path, (DWORD)(wcslen(path) + 1) * 2);
			RegSetValueExW(sub, L"ThreadingModel", 0, REG_SZ, (BYTE *)L"Both", 10);
			RegCloseKey(sub);
		}
		RegCloseKey(k);
		REGPINTYPES type = {&MEDIATYPE_Video, &MEDIASUBTYPE_NV12};
		REGFILTERPINS2 pin = {REG_PINFLAG_B_OUTPUT, 1, 1, &type, 0, nullptr, &PIN_CATEGORY_CAPTURE};
		REGFILTER2 reg = {};
		reg.dwVersion = 2;
		reg.dwMerit = MERIT_DO_NOT_USE;
		reg.cPins2 = 1;
		reg.rgPins2 = &pin;
		hr = mapper->RegisterFilter(id, name, nullptr, &CLSID_VideoInputDeviceCategory, nullptr, &reg);
	}
	if (mapper) mapper->Release();
	if (SUCCEEDED(init)) CoUninitialize();
	return hr;
}
STDAPI DllRegisterServer() { return registration(true); }
STDAPI DllUnregisterServer() { return registration(false); }

BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID)
{
	if (reason == DLL_PROCESS_ATTACH) { module = h; DisableThreadLibraryCalls(h); }
	return TRUE;
}

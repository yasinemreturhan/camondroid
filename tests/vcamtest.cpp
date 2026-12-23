// Runs the virtual camera DLL in a DirectShow graph without registering it.
#include <dshow.h>
#include <stdio.h>
static const CLSID kNull = {0xC1F400A4, 0x3F08, 0x11d3, {0x9F, 0x0B, 0x00, 0x60, 0x08, 0x03, 0x9E, 0x37}};
static int failed;
#define CHECK(x) do { HRESULT hr_ = (x); printf("%s %08lx %s\n", FAILED(hr_) ? "FAIL" : "ok  ", hr_, #x); if (FAILED(hr_)) failed = 1; } while (0)
int wmain(int argc, wchar_t **argv)
{
	CoInitializeEx(nullptr, COINIT_MULTITHREADED);
	HMODULE m = LoadLibraryW(argv[1]);
	auto get = (HRESULT(STDAPICALLTYPE *)(REFCLSID, REFIID, void **))GetProcAddress(m, "DllGetClassObject");
	auto unload = (HRESULT(STDAPICALLTYPE *)())GetProcAddress(m, "DllCanUnloadNow");
	CLSID id = {0x6b0e7a51, 0x3c5d, 0x4e0b, {0x9d, 0x43, 0x70, 0xc1, 0xf2, 0xa9, 0xe1, 0x10}};
	IClassFactory *f = nullptr; IBaseFilter *cam = nullptr, *sink = nullptr; IGraphBuilder *g = nullptr; IMediaControl *c = nullptr;
	IEnumPins *e = nullptr; IPin *out = nullptr, *in = nullptr; IAMStreamConfig *cfg = nullptr;
	CHECK(get(id, IID_PPV_ARGS(&f)));
	CHECK(f->CreateInstance(nullptr, IID_PPV_ARGS(&cam)));
	CHECK(CoCreateInstance(kNull, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&sink)));
	CHECK(CoCreateInstance(CLSID_FilterGraph, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&g)));
	CHECK(g->AddFilter(cam, L"cam"));
	CHECK(g->AddFilter(sink, L"sink"));
	cam->EnumPins(&e); e->Next(1, &out, nullptr); e->Release();
	sink->EnumPins(&e); e->Next(1, &in, nullptr); e->Release();
	CHECK(out->QueryInterface(&cfg));
	int n = 0, size = 0;
	CHECK(cfg->GetNumberOfCapabilities(&n, &size));
	g->QueryInterface(&c);
	for (int i = 0; i < n; i++) {
		AM_MEDIA_TYPE *mt; VIDEO_STREAM_CONFIG_CAPS caps;
		CHECK(cfg->GetStreamCaps(i, &mt, (BYTE *)&caps));
		CHECK(cfg->SetFormat(mt));
		CoTaskMemFree(mt->pbFormat); CoTaskMemFree(mt);
		CHECK(g->ConnectDirect(out, in, nullptr));
		CHECK(c->Pause());
		CHECK(c->Run());
		Sleep(200);
		CHECK(c->Stop());
		CHECK(g->Disconnect(out)); CHECK(g->Disconnect(in));
	}
	cfg->Release(); in->Release(); out->Release(); c->Release(); g->Release(); sink->Release(); cam->Release(); f->Release();
	CHECK(unload() == S_OK ? S_OK : E_FAIL);
	return failed;
}

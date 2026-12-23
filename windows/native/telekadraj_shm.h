// Shared memory contract between Telekadraj.exe (writer) and the OBS plugin /
// virtual camera (readers). Keep in sync with FrameHub.cs.
#pragma once
#include <stdint.h>
#include <windows.h>

#define PC_MAGIC 0x31434350u
#define PC_CAMERAS 4
#define PC_BUFFERS 3
#define PC_FRAME_BYTES (1920 * 1088 * 3 / 2)
#define PC_AUDIO_SAMPLES 48000
#define PC_HEADER_BYTES 4096

#pragma pack(push, 8)
typedef struct {
	volatile LONG64 seq; // odd while being written
	uint32_t width, height;
	uint32_t bt709, full_range;
} pc_frame_t;

typedef struct {
	uint32_t magic;
	uint32_t live;
	volatile LONG64 heartbeat; // QueryPerformanceCounter
	volatile LONG64 frames;    // frames published; newest buffer = (frames - 1) % PC_BUFFERS
	volatile LONG64 audio_pos; // total mono float samples written, 48 kHz
	pc_frame_t frame[PC_BUFFERS];
	volatile LONG video_delay; // ms from the lens to this memory, 0 = not known yet
	volatile LONG audio_lag;   // ms the phone's sound arrives after its picture (negative = before)
} pc_header_t;
#pragma pack(pop)

#define PC_TOTAL_BYTES (PC_HEADER_BYTES + PC_BUFFERS * PC_FRAME_BYTES + PC_AUDIO_SAMPLES * 4)

typedef struct {
	HANDLE map;
	pc_header_t *h;
	int camera;
} pc_reader_t;

static inline void pc_close(pc_reader_t *r)
{
	if (r->h) UnmapViewOfFile(r->h);
	if (r->map) CloseHandle(r->map);
	r->h = NULL;
	r->map = NULL;
}

static inline int pc_live(pc_reader_t *r)
{
	LARGE_INTEGER now, freq;
	if (!r->h) {
		wchar_t name[32];
		wsprintfW(name, L"Local\\Telekadraj.1.%d", r->camera);
		r->map = OpenFileMappingW(FILE_MAP_READ, FALSE, name);
		if (!r->map) return 0;
		r->h = (pc_header_t *)MapViewOfFile(r->map, FILE_MAP_READ, 0, 0, PC_TOTAL_BYTES);
		if (!r->h) { pc_close(r); return 0; }
	}
	QueryPerformanceCounter(&now);
	QueryPerformanceFrequency(&freq);
	return r->h->magic == PC_MAGIC && r->h->live && now.QuadPart - r->h->heartbeat < 3 * freq.QuadPart;
}

static inline const uint8_t *pc_pixels(pc_reader_t *r, int i)
{
	return (const uint8_t *)r->h + PC_HEADER_BYTES + (size_t)i * PC_FRAME_BYTES;
}

static inline const float *pc_audio(pc_reader_t *r)
{
	return (const float *)((const uint8_t *)r->h + PC_HEADER_BYTES + (size_t)PC_BUFFERS * PC_FRAME_BYTES);
}

// Copies the newest frame if it is newer than *last. Returns 1 on success.
static inline int pc_read(pc_reader_t *r, LONG64 *last, uint8_t *dst, pc_frame_t *info)
{
	for (int tries = 0; tries < 3; tries++) {
		LONG64 n = r->h->frames;
		if (n == 0 || n == *last) return 0;
		int i = (int)((n - 1) % PC_BUFFERS);
		const pc_frame_t *f = &r->h->frame[i];
		LONG64 s = f->seq;
		MemoryBarrier();
		*info = *f;
		size_t bytes = (size_t)info->width * info->height * 3 / 2;
		if ((s & 1) || bytes == 0 || bytes > PC_FRAME_BYTES) continue;
		memcpy(dst, pc_pixels(r, i), bytes);
		MemoryBarrier();
		if (f->seq == s) { *last = n; return 1; }
	}
	return 0;
}

// Measures real delay: the test sender paints its clock as a 40-bit barcode, this reads it back from shared memory.
#include <stdio.h>
#include <stdlib.h>
#include "../windows/native/telekadraj_shm.h"

static double now_ms(void)
{
	FILETIME t;
	GetSystemTimePreciseAsFileTime(&t);
	return ((((ULONGLONG)t.dwHighDateTime << 32) | t.dwLowDateTime) - 116444736000000000ULL) / 10000.0;
}
static int cmp(const void *a, const void *b) { double d = *(double *)a - *(double *)b; return (d > 0) - (d < 0); }

int main(int argc, char **argv)
{
	pc_reader_t r = {0};
	r.camera = argc > 1 ? atoi(argv[1]) : 1;
	double seconds = argc > 2 ? atof(argv[2]) : 10, start = now_ms(), prev = 0, gap = 0;
	static double delay[100000];
	int n = 0, bad = 0, frames = 0;
	uint8_t *px = malloc(PC_FRAME_BYTES);
	pc_frame_t f = {0};
	LONG64 last = 0, audio0 = -1;
	timeBeginPeriod(1);
	while (now_ms() - start < seconds * 1000) {
		if (!pc_live(&r)) { pc_close(&r); Sleep(20); continue; }
		if (audio0 < 0) audio0 = r.h->audio_pos;
		if (!pc_read(&r, &last, px, &f)) { Sleep(1); continue; }
		double now = now_ms();
		if (prev && now - prev > gap) gap = now - prev;
		prev = now;
		frames++;
		ULONGLONG v = 0;
		for (int b = 0; b < 40; b++) {
			int x = (int)((b + 0.5) * f.width / 40), y = f.height / 8;
			v = v << 1 | (px[(size_t)y * f.width + x] > 125);
		}
		double d = (double)((ULONGLONG)now & 0xFFFFFFFFFFULL) - (double)v;
		if (d >= -5 && d < 3000) delay[n++] = d; else bad++;
	}
	qsort(delay, n, sizeof(double), cmp);
	float peak = 0;
	if (r.h) for (int i = 0; i < PC_AUDIO_SAMPLES; i++) { float a = pc_audio(&r)[i]; if (a > peak) peak = a; }
	printf("{\"frames\":%d,\"fps\":%.1f,\"w\":%u,\"h\":%u,\"bt709\":%u,\"unread\":%d,\"p50\":%.0f,\"p95\":%.0f,\"max\":%.0f,\"maxGap\":%.0f,\"audioSamples\":%lld,\"audioPeak\":%.2f}\n",
		frames, frames / seconds, f.width, f.height, f.bt709, bad, n ? delay[n / 2] : -1, n ? delay[n * 95 / 100] : -1, n ? delay[n - 1] : -1, gap,
		r.h ? r.h->audio_pos - audio0 : 0, peak);
	return n ? 0 : 1;
}

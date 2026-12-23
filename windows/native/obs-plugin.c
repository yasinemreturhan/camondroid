// SPDX-License-Identifier: GPL-2.0-or-later
// OBS source "Telekadraj": takes the newest frame from shared memory, no queue in between.
#include <obs-module.h>
#include <util/platform.h>
#include <util/threading.h>
#include "telekadraj_shm.h"

OBS_DECLARE_MODULE()
OBS_MODULE_USE_DEFAULT_LOCALE("telekadraj", "en-US")

struct telekadraj {
	obs_source_t *source;
	pthread_t thread;
	volatile bool stop;
	volatile long camera;
	volatile bool auto_sync;
	int drifting; // checks in a row that found the phone's sound out of place
	int64_t last_own; // offset the previous check asked for
	uint8_t *pixels;
};

static const char *get_name(void *unused)
{
	UNUSED_PARAMETER(unused);
	return "Telekadraj";
}

static void send_video(struct telekadraj *p, const pc_frame_t *f)
{
	struct obs_source_frame frame = {0};
	frame.format = VIDEO_FORMAT_NV12;
	frame.width = f->width;
	frame.height = f->height;
	frame.data[0] = p->pixels;
	frame.data[1] = p->pixels + (size_t)f->width * f->height;
	frame.linesize[0] = frame.linesize[1] = f->width;
	frame.full_range = f->full_range != 0;
	frame.timestamp = os_gettime_ns();
	video_format_get_parameters_for_format(f->bt709 ? VIDEO_CS_709 : VIDEO_CS_601,
		f->full_range ? VIDEO_RANGE_FULL : VIDEO_RANGE_PARTIAL, VIDEO_FORMAT_NV12,
		frame.color_matrix, frame.color_range_min, frame.color_range_max);
	obs_source_output_video(p->source, &frame);
}

static void send_audio(struct telekadraj *p, pc_reader_t *r, LONG64 *pos, uint64_t *next)
{
	LONG64 end = r->h->audio_pos;
	if (*pos < 0 || end < *pos || end - *pos > PC_AUDIO_SAMPLES / 4) *pos = end;
	while (*pos < end) {
		uint32_t at = (uint32_t)(*pos % PC_AUDIO_SAMPLES);
		uint32_t n = (uint32_t)min(end - *pos, PC_AUDIO_SAMPLES - at);
		uint64_t length = (uint64_t)n * 1000000000ULL / 48000, now = os_gettime_ns() - length;
		if (*next + 60000000ULL < now || *next > now + 60000000ULL) *next = now;
		struct obs_source_audio audio = {0};
		audio.data[0] = (const uint8_t *)(pc_audio(r) + at);
		audio.frames = n;
		audio.speakers = SPEAKERS_MONO;
		audio.format = AUDIO_FORMAT_FLOAT;
		audio.samples_per_sec = 48000;
		audio.timestamp = *next;
		obs_source_output_audio(p->source, &audio);
		*next += length;
		*pos += n;
	}
}

// OBS ignores timestamps of unbuffered sources, so sound is aligned through its sync offset.
// Every change is a gap in the sound, so once aligned only a clear and lasting drift is corrected.
#define SYNC_STEP_NS 45000000LL
#define SYNC_CHECKS 5

static struct telekadraj *volatile mic_owner;

struct mic_sync {
	int64_t offset;
};

static bool sync_mic(void *data, obs_source_t *mic)
{
	const int64_t want = ((struct mic_sync *)data)->offset;
	const char *id = obs_source_get_unversioned_id(mic);
	if (!id || strcmp(id, "wasapi_input_capture") != 0) return true;
	int64_t now = obs_source_get_sync_offset(mic);
	obs_data_t *priv = obs_source_get_private_settings(mic);
	int64_t ours = obs_data_get_int(priv, "telekadraj_offset");
	// Never touch an offset the user has set.
	if (now == ours && now != want && (want == 0 || now == 0 || llabs(want - now) >= SYNC_STEP_NS)) {
		obs_source_set_sync_offset(mic, want);
		obs_data_set_int(priv, "telekadraj_offset", want);
	}
	obs_data_release(priv);
	return true;
}

static void sync_mics(struct telekadraj *p, int64_t offset)
{
	struct telekadraj *owner = InterlockedCompareExchangePointer((PVOID volatile *)&mic_owner, p, NULL);
	if (owner && owner != p) return;
	struct mic_sync s = {offset};
	obs_enum_sources(sync_mic, &s);
	if (offset == 0) InterlockedExchangePointer((PVOID volatile *)&mic_owner, NULL);
}

static void sync_sound(struct telekadraj *p, pc_reader_t *r)
{
	int64_t delay = r->h->video_delay;
	if (delay <= 0) return;
	int64_t own = -(int64_t)r->h->audio_lag * 1000000, now = obs_source_get_sync_offset(p->source);
	p->drifting = llabs(own - now) >= SYNC_STEP_NS ? p->drifting + 1 : 0;
	bool steady = llabs(own - p->last_own) <= 15000000; // the first seconds of a connection measure badly
	p->last_own = own;
	if (steady && (p->drifting >= SYNC_CHECKS || (now == 0 && llabs(own) >= 5000000))) {
		obs_source_set_sync_offset(p->source, own);
		p->drifting = 0;
	}
	// A new picture waits half an OBS frame on average before it is drawn.
	sync_mics(p, delay * 1000000 + (int64_t)obs_get_frame_interval_ns() / 2);
}

static void *run(void *data)
{
	struct telekadraj *p = data;
	pc_reader_t reader = {0};
	LONG64 last = 0, audio = -1;
	uint64_t next_audio = 0;
	bool shown = false, synced = false;
	uint64_t next_sync = 0, lost_at = 0;
	os_set_thread_name("telekadraj");
	SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
	HANDLE timer = CreateWaitableTimerExW(NULL, NULL, 2 /* high resolution */, TIMER_ALL_ACCESS);
	while (!p->stop) {
		if (reader.camera != p->camera) {
			pc_close(&reader);
			reader.camera = p->camera;
			last = 0;
			audio = -1;
		}
		if (!pc_live(&reader)) {
			if (shown) obs_source_output_video(p->source, NULL);
			shown = false;
			if (!lost_at) lost_at = os_gettime_ns();
			// Keep the microphone steady through short reconnects.
			if (synced && os_gettime_ns() - lost_at > 15000000000ULL) {
				sync_mics(p, 0);
				synced = false;
			}
			audio = -1;
			pc_close(&reader);
			last = 0;
			os_sleep_ms(100);
			continue;
		}
		pc_frame_t info;
		if (pc_read(&reader, &last, p->pixels, &info)) {
			send_video(p, &info);
			shown = true;
		}
		send_audio(p, &reader, &audio, &next_audio);
		if (lost_at) next_sync = os_gettime_ns() + 4000000000ULL; // let the measurement settle
		lost_at = 0;
		if (os_gettime_ns() >= next_sync) {
			next_sync = os_gettime_ns() + 2000000000ULL;
			if (p->auto_sync) sync_sound(p, &reader);
			else if (synced) sync_mics(p, 0);
			synced = p->auto_sync;
		}
		LARGE_INTEGER due = {.QuadPart = -10000};
		if (timer && SetWaitableTimer(timer, &due, 0, NULL, NULL, FALSE)) WaitForSingleObject(timer, 5);
		else os_sleep_ms(1);
	}
	if (synced) sync_mics(p, 0);
	if (timer) CloseHandle(timer);
	pc_close(&reader);
	return NULL;
}

static void update(void *data, obs_data_t *settings)
{
	struct telekadraj *p = data;
	p->camera = (long)obs_data_get_int(settings, "camera");
	p->auto_sync = obs_data_get_bool(settings, "auto_sync");
}

static void destroy(void *data)
{
	struct telekadraj *p = data;
	p->stop = true;
	pthread_join(p->thread, NULL);
	bfree(p->pixels);
	bfree(p);
}

static void *create(obs_data_t *settings, obs_source_t *source)
{
	struct telekadraj *p = bzalloc(sizeof(*p));
	p->source = source;
	p->pixels = bmalloc(PC_FRAME_BYTES);
	obs_source_set_async_unbuffered(source, true);
	obs_source_set_async_decoupled(source, true);
	update(p, settings);
	if (pthread_create(&p->thread, NULL, run, p) != 0) {
		bfree(p->pixels);
		bfree(p);
		return NULL;
	}
	return p;
}

static void defaults(obs_data_t *settings)
{
	obs_data_set_default_int(settings, "camera", 1);
	obs_data_set_default_bool(settings, "auto_sync", true);
}

static obs_properties_t *properties(void *data)
{
	UNUSED_PARAMETER(data);
	obs_properties_t *props = obs_properties_create();
	obs_property_t *list = obs_properties_add_list(props, "camera", obs_module_text("Camera"), OBS_COMBO_TYPE_LIST, OBS_COMBO_FORMAT_INT);
	for (int i = 1; i <= PC_CAMERAS; i++) {
		char name[32];
		snprintf(name, sizeof(name), "Telekadraj %d", i);
		obs_property_list_add_int(list, name, i);
	}
	obs_properties_add_bool(props, "auto_sync", obs_module_text("AutoSync"));
	return props;
}

static struct obs_source_info info = {
	.id = "telekadraj_source",
	.type = OBS_SOURCE_TYPE_INPUT,
	.output_flags = OBS_SOURCE_ASYNC_VIDEO | OBS_SOURCE_AUDIO | OBS_SOURCE_DO_NOT_DUPLICATE,
	.icon_type = OBS_ICON_TYPE_CAMERA,
	.get_name = get_name,
	.create = create,
	.destroy = destroy,
	.update = update,
	.get_defaults = defaults,
	.get_properties = properties,
};

bool obs_module_load(void)
{
	obs_register_source(&info);
	return true;
}

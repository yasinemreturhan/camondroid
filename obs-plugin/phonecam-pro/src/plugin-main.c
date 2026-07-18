#include <obs-module.h>

#include <string.h>

#include "phonecam-ports.h"

#define PHONECAM_SOURCE_ID "phonecam_pro_source"
#define DEFAULT_VIDEO_PORT 5600
#define DEFAULT_AUDIO_PORT 5602

OBS_DECLARE_MODULE()
OBS_MODULE_USE_DEFAULT_LOCALE("phonecam-pro", "en-US")

struct phonecam_source {
	obs_source_t *source;
	obs_source_t *video;
	obs_source_t *audio;
	bool audio_enabled;
};

static const char *phonecam_source_name(void *unused)
{
	UNUSED_PARAMETER(unused);
	return obs_module_text("PhoneCamSource");
}

static obs_source_t *create_media_source(const char *name, const char *url, const char *input_format,
					 bool hardware_decode)
{
	obs_data_t *settings = obs_data_create();
	obs_data_set_bool(settings, "is_local_file", false);
	obs_data_set_string(settings, "input", url);
	obs_data_set_string(settings, "input_format", input_format);
	obs_data_set_bool(settings, "restart_on_activate", false);
	obs_data_set_bool(settings, "close_when_inactive", false);
	obs_data_set_bool(settings, "clear_on_media_end", true);
	obs_data_set_bool(settings, "hw_decode", hardware_decode);
	obs_data_set_int(settings, "buffering_mb", 0);
	obs_data_set_int(settings, "reconnect_delay_sec", 1);
	obs_data_set_string(settings, "ffmpeg_options", "fflags=nobuffer");
	obs_source_t *source = obs_source_create_private("ffmpeg_source", name, settings);
	obs_data_release(settings);
	return source;
}

static bool update_media_source(obs_source_t *source, uint16_t port, const char *format, bool hardware_decode)
{
	char url[64];
	if (!source || !phonecam_build_loopback_udp_url(url, sizeof(url), port))
		return false;

	obs_data_t *settings = obs_source_get_settings(source);
	obs_data_set_bool(settings, "is_local_file", false);
	obs_data_set_string(settings, "input", url);
	obs_data_set_string(settings, "input_format", format);
	obs_data_set_bool(settings, "restart_on_activate", false);
	obs_data_set_bool(settings, "close_when_inactive", false);
	obs_data_set_bool(settings, "hw_decode", hardware_decode);
	obs_data_set_int(settings, "buffering_mb", 0);
	obs_data_set_int(settings, "reconnect_delay_sec", 1);
	obs_data_set_string(settings, "ffmpeg_options", "fflags=nobuffer");
	obs_source_update(source, settings);
	obs_data_release(settings);
	return true;
}

static void phonecam_source_update(void *data, obs_data_t *settings)
{
	struct phonecam_source *context = data;
	const int64_t video_port_value = obs_data_get_int(settings, "video_port");
	const int64_t audio_port_value = obs_data_get_int(settings, "audio_port");
	const bool hardware_decode = obs_data_get_bool(settings, "hardware_decode");
	context->audio_enabled = obs_data_get_bool(settings, "audio_enabled");

	if (!phonecam_port_is_valid(video_port_value) || !phonecam_port_is_valid(audio_port_value)) {
		blog(LOG_ERROR, "[PhoneCam Pro] Invalid localhost media port configuration");
		return;
	}

	update_media_source(context->video, (uint16_t)video_port_value, "mpegts", hardware_decode);
	update_media_source(context->audio, (uint16_t)audio_port_value, "ogg", false);
}

static void *phonecam_source_create(obs_data_t *settings, obs_source_t *source)
{
	char video_url[64];
	char audio_url[64];
	phonecam_build_loopback_udp_url(video_url, sizeof(video_url), DEFAULT_VIDEO_PORT);
	phonecam_build_loopback_udp_url(audio_url, sizeof(audio_url), DEFAULT_AUDIO_PORT);

	struct phonecam_source *context = bzalloc(sizeof(*context));
	context->source = source;
	context->video = create_media_source("PhoneCam Pro internal video", video_url, "mpegts", true);
	context->audio = create_media_source("PhoneCam Pro internal audio", audio_url, "ogg", false);
	if (!context->video || !context->audio) {
		blog(LOG_ERROR, "[PhoneCam Pro] OBS FFmpeg Media Source is unavailable");
		if (context->video)
			obs_source_release(context->video);
		if (context->audio)
			obs_source_release(context->audio);
		bfree(context);
		return NULL;
	}

	phonecam_source_update(context, settings);
	return context;
}

static void phonecam_source_destroy(void *data)
{
	struct phonecam_source *context = data;
	if (!context)
		return;
	obs_source_release(context->audio);
	obs_source_release(context->video);
	bfree(context);
}

static uint32_t phonecam_source_width(void *data)
{
	const struct phonecam_source *context = data;
	return context->video ? obs_source_get_width(context->video) : 0;
}

static uint32_t phonecam_source_height(void *data)
{
	const struct phonecam_source *context = data;
	return context->video ? obs_source_get_height(context->video) : 0;
}

static void phonecam_source_render(void *data, gs_effect_t *effect)
{
	UNUSED_PARAMETER(effect);
	const struct phonecam_source *context = data;
	if (context->video)
		obs_source_video_render(context->video);
}

static void phonecam_enum_sources(void *data, obs_source_enum_proc_t callback, void *parameter)
{
	struct phonecam_source *context = data;
	if (context->video)
		callback(context->source, context->video, parameter);
	if (context->audio_enabled && context->audio)
		callback(context->source, context->audio, parameter);
}

static bool phonecam_audio_render(void *data, uint64_t *timestamp_out,
				  struct obs_source_audio_mix *audio_output, uint32_t mixers,
				  size_t channels, size_t sample_rate)
{
	UNUSED_PARAMETER(sample_rate);
	struct phonecam_source *context = data;
	if (!context->audio_enabled || !context->audio || obs_source_audio_pending(context->audio))
		return false;

	const uint64_t timestamp = obs_source_get_audio_timestamp(context->audio);
	if (!timestamp)
		return false;

	struct obs_source_audio_mix child_audio;
	obs_source_get_audio_mix(context->audio, &child_audio);
	const uint32_t child_mixers = obs_source_get_audio_mixers(context->audio);
	for (size_t mix = 0; mix < MAX_AUDIO_MIXES; ++mix) {
		const uint32_t mask = 1U << mix;
		if ((mixers & mask) == 0 || (child_mixers & mask) == 0)
			continue;
		for (size_t channel = 0; channel < channels; ++channel) {
			memcpy(audio_output->output[mix].data[channel], child_audio.output[mix].data[channel],
			       AUDIO_OUTPUT_FRAMES * sizeof(float));
		}
	}
	*timestamp_out = timestamp;
	return true;
}

static void phonecam_source_defaults(obs_data_t *settings)
{
	obs_data_set_default_int(settings, "video_port", DEFAULT_VIDEO_PORT);
	obs_data_set_default_int(settings, "audio_port", DEFAULT_AUDIO_PORT);
	obs_data_set_default_bool(settings, "audio_enabled", true);
	obs_data_set_default_bool(settings, "hardware_decode", true);
}

static obs_properties_t *phonecam_source_properties(void *data)
{
	UNUSED_PARAMETER(data);
	obs_properties_t *properties = obs_properties_create();
	obs_properties_add_text(properties, "usage", obs_module_text("UsageHint"), OBS_TEXT_INFO);
	obs_properties_add_int(properties, "video_port", obs_module_text("VideoPort"), 1024, UINT16_MAX, 1);
	obs_properties_add_bool(properties, "audio_enabled", obs_module_text("AudioEnabled"));
	obs_properties_add_int(properties, "audio_port", obs_module_text("AudioPort"), 1024, UINT16_MAX, 1);
	obs_properties_add_bool(properties, "hardware_decode", obs_module_text("HardwareDecode"));
	return properties;
}

static struct obs_source_info phonecam_source_info = {
	.id = PHONECAM_SOURCE_ID,
	.type = OBS_SOURCE_TYPE_INPUT,
	.output_flags = OBS_SOURCE_VIDEO | OBS_SOURCE_CUSTOM_DRAW | OBS_SOURCE_COMPOSITE,
	.get_name = phonecam_source_name,
	.create = phonecam_source_create,
	.destroy = phonecam_source_destroy,
	.update = phonecam_source_update,
	.get_defaults = phonecam_source_defaults,
	.get_properties = phonecam_source_properties,
	.get_width = phonecam_source_width,
	.get_height = phonecam_source_height,
	.video_render = phonecam_source_render,
	.audio_render = phonecam_audio_render,
	.enum_active_sources = phonecam_enum_sources,
	.enum_all_sources = phonecam_enum_sources,
};

MODULE_EXPORT const char *obs_module_description(void)
{
	return "PhoneCam Pro video and phone microphone source";
}

bool obs_module_load(void)
{
	obs_register_source(&phonecam_source_info);
	blog(LOG_INFO, "[PhoneCam Pro] plugin %s loaded", PHONECAM_PLUGIN_VERSION);
	return true;
}

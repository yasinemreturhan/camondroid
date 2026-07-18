#include <obs.h>

#include <stdio.h>

static bool load_module(const char *binary_path, const char *data_path)
{
	obs_module_t *module = NULL;
	const int result = obs_open_module(&module, binary_path, data_path);
	if (result != MODULE_SUCCESS) {
		fprintf(stderr, "obs_open_module failed for %s: %d\n", binary_path, result);
		return false;
	}
	if (!obs_init_module(module)) {
		fprintf(stderr, "obs_init_module failed for %s\n", binary_path);
		return false;
	}
	return true;
}

int main(int argc, char **argv)
{
	if (argc != 5) {
		fprintf(stderr, "usage: smoke <obs-ffmpeg.so> <obs-ffmpeg-data> <phonecam.so> <phonecam-data>\n");
		return 2;
	}
	if (!obs_startup("en-US", NULL, NULL))
		return 3;
	if (!load_module(argv[1], argv[2]) || !load_module(argv[3], argv[4])) {
		obs_shutdown();
		return 4;
	}

	obs_data_t *settings = obs_data_create();
	obs_data_set_int(settings, "video_port", 5600);
	obs_data_set_int(settings, "audio_port", 5602);
	obs_data_set_bool(settings, "audio_enabled", true);
	obs_data_set_bool(settings, "hardware_decode", false);
	obs_source_t *source = obs_source_create("phonecam_pro_source", "PhoneCam smoke", settings, NULL);
	obs_data_release(settings);
	if (!source) {
		fprintf(stderr, "PhoneCam source creation failed\n");
		obs_shutdown();
		return 5;
	}

	obs_properties_t *properties = obs_source_properties(source);
	if (!properties) {
		obs_source_release(source);
		obs_shutdown();
		return 6;
	}
	obs_properties_destroy(properties);
	obs_source_release(source);
	obs_shutdown();
	return 0;
}

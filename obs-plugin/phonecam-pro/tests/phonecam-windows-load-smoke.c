#include <windows.h>

#include <stdint.h>
#include <stdio.h>
#include <string.h>

typedef uint32_t (*obs_module_ver_proc)(void);

int main(int argc, char **argv)
{
	if (argc != 3) {
		fprintf(stderr, "usage: phonecam-windows-load-smoke <obs.dll> <phonecam-pro.dll>\n");
		return 2;
	}

	HMODULE obs = LoadLibraryExA(argv[1], NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
	if (!obs) {
		fprintf(stderr, "obs.dll load failed: %lu\n", GetLastError());
		return 3;
	}

	HMODULE plugin = LoadLibraryExA(argv[2], NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
	if (!plugin) {
		fprintf(stderr, "phonecam-pro.dll load failed: %lu\n", GetLastError());
		FreeLibrary(obs);
		return 4;
	}

	FARPROC module_ver_address = GetProcAddress(plugin, "obs_module_ver");
	if (!module_ver_address) {
		fprintf(stderr, "obs_module_ver export is missing\n");
		FreeLibrary(plugin);
		FreeLibrary(obs);
		return 5;
	}
	obs_module_ver_proc module_ver;
	memcpy(&module_ver, &module_ver_address, sizeof(module_ver));

	printf("PhoneCam Pro plugin loaded; module API=%lu\n", (unsigned long)module_ver());
	FreeLibrary(plugin);
	FreeLibrary(obs);
	return 0;
}

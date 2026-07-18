#include "../src/phonecam-ports.h"

#include <string.h>

#define CHECK(condition) \
	do { \
		if (!(condition)) \
			return __LINE__; \
	} while (0)

int main(void)
{
	char url[64];
	CHECK(!phonecam_port_is_valid(0));
	CHECK(!phonecam_port_is_valid(1023));
	CHECK(phonecam_port_is_valid(5600));
	CHECK(phonecam_port_is_valid(65535));
	CHECK(!phonecam_port_is_valid(65536));
	CHECK(phonecam_build_loopback_udp_url(url, sizeof(url), 5600));
	CHECK(strcmp(url, "udp://127.0.0.1:5600") == 0);
	CHECK(!phonecam_build_loopback_udp_url(url, 5, 5600));
	return 0;
}

#include "phonecam-ports.h"

#include <stdio.h>

bool phonecam_port_is_valid(int64_t port)
{
	return port >= 1024 && port <= UINT16_MAX;
}

bool phonecam_build_loopback_udp_url(char *destination, size_t destination_size, uint16_t port)
{
	if (!destination || destination_size == 0 || !phonecam_port_is_valid(port))
		return false;

	const int written = snprintf(destination, destination_size, "udp://127.0.0.1:%u", port);
	return written > 0 && (size_t)written < destination_size;
}

#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

bool phonecam_port_is_valid(int64_t port);
bool phonecam_build_loopback_udp_url(char *destination, size_t destination_size, uint16_t port);

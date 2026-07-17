package com.phonecam.pro.core.network

import kotlinx.serialization.json.Json

/** Shared wire JSON settings; protocol defaults such as version and codec must be transmitted. */
val PhoneCamProtocolJson = Json {
    encodeDefaults = true
    ignoreUnknownKeys = true
}

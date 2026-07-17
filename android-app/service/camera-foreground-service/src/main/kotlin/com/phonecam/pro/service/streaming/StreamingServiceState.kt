package com.phonecam.pro.service.streaming

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

sealed interface StreamingServiceState {
    data object Idle : StreamingServiceState
    data class Connecting(val computerName: String, val attempt: Int) : StreamingServiceState
    data class Streaming(
        val computerName: String,
        val cameraId: String,
        val width: Int,
        val height: Int,
        val fps: Int,
        val encodedFrames: Long,
        val droppedFrames: Long,
    ) : StreamingServiceState
    data class Reconnecting(val computerName: String, val delaySeconds: Int) : StreamingServiceState
    data class SafetyStopped(val reason: String) : StreamingServiceState
    data class Error(val userMessage: String, val technicalCode: String) : StreamingServiceState
}

object StreamingServiceStateStore {
    private val mutable = MutableStateFlow<StreamingServiceState>(StreamingServiceState.Idle)
    val state: StateFlow<StreamingServiceState> = mutable.asStateFlow()
    internal fun update(state: StreamingServiceState) { mutable.value = state }
}

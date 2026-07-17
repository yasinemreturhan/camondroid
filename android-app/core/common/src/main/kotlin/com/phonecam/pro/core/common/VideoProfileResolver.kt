package com.phonecam.pro.core.common

/** Resolves MVP targets only when Camera2 reports a compatible output and frame rate. */
object VideoProfileResolver {
    private val mvpTargetSizes = setOf(
        VideoSize(width = 1280, height = 720),
        VideoSize(width = 1920, height = 1080),
    )
    private const val MVP_FPS = 30

    fun resolveMvpProfiles(camera: CameraDescriptor): List<VideoProfile> {
        val cameraSupports30Fps = camera.fpsRanges.any { it.includes(MVP_FPS) }
        if (!cameraSupports30Fps) return emptyList()

        return camera.outputCapabilities
            .asSequence()
            .filter { it.size in mvpTargetSizes }
            .filter { it.maximumFps == null || it.maximumFps >= MVP_FPS }
            .map { VideoProfile(size = it.size, fps = MVP_FPS) }
            .distinct()
            .sortedBy { it.size.pixels }
            .toList()
    }
}

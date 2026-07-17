package com.phonecam.pro.core.common

/** Resolves camera output/frame-rate intersections; encoder support is checked separately. */
object VideoProfileResolver {
    private val mvpTargetSizes = setOf(
        VideoSize(width = 1280, height = 720),
        VideoSize(width = 1920, height = 1080),
    )
    private val targetFps = listOf(30, 60)

    fun resolveMvpProfiles(camera: CameraDescriptor): List<VideoProfile> {
        return camera.outputCapabilities
            .asSequence()
            .filter { it.size in mvpTargetSizes }
            .flatMap { output ->
                targetFps.asSequence()
                    .filter { fps -> camera.fpsRanges.any { it.includes(fps) } }
                    .filter { fps -> output.maximumFps == null && fps == 30 || (output.maximumFps ?: 0) >= fps }
                    .map { fps -> VideoProfile(size = output.size, fps = fps) }
            }
            .distinct()
            .sortedWith(compareBy<VideoProfile> { it.size.pixels }.thenBy { it.fps })
            .toList()
    }
}

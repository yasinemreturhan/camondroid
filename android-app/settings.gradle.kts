pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "PhoneCamPro"

include(":app")
include(":core:common")
include(":core:media")
include(":core:network")
include(":core:security")
include(":core:telemetry")
include(":feature:camera")
include(":service:camera-foreground-service")

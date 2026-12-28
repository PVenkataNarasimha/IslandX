// IslandX for Android: the island on the phone, linked with IslandX on the PC (see IslandX.Core/PhoneLink.cs).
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
rootProject.name = "IslandX"
include(":app")

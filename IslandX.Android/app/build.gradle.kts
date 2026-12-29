plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// The same version as the other apps. Phones go by the number, which must grow with every release: 1.2.3 is 1002003.
val version = Regex("<Version>(\\d+)\\.(\\d+)\\.(\\d+)</Version>").find(rootDir.resolve("../Directory.Build.props").readText())
    ?: error("No <Version> in Directory.Build.props.")
val (major, minor, patch) = version.destructured

android {
    namespace = "io.github.islandx.phone"
    compileSdk = 35

    defaultConfig {
        applicationId = "io.github.islandx.phone"
        // Android 8: the oldest with overlay windows of this kind and notification channels.
        minSdk = 26
        targetSdk = 35
        versionCode = major.toInt() * 1_000_000 + minor.toInt() * 1_000 + patch.toInt()
        versionName = "$major.$minor.$patch"
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
}

// Nothing but Android itself on the phone; the tests run the link's code on the computer.
dependencies {
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")
}

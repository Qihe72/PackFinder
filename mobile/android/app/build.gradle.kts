plugins {
    id("com.android.application")
    id("kotlin-android")
    // The Flutter Gradle Plugin must be applied after the Android and Kotlin Gradle plugins.
    id("dev.flutter.flutter-gradle-plugin")
}

android {
    namespace = "cn.packfinder.packfinder"
    compileSdk = flutter.compileSdkVersion
    ndkVersion = "28.2.13676358"
    buildToolsVersion = "36.0.0"

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = JavaVersion.VERSION_17.toString()
    }

    defaultConfig {
        // TODO: Specify your own unique Application ID (https://developer.android.com/studio/build/application-id.html).
        applicationId = "cn.packfinder.packfinder"
        // You can update the following values to match your application needs.
        // For more information, see: https://flutter.dev/to/review-gradle-config.
        minSdk = 24
        targetSdk = flutter.targetSdkVersion
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    val preview = System.getenv("PACKFINDER_LOCAL_PREVIEW") == "1"
    val keyPath = System.getenv("PACKFINDER_KEYSTORE")
    if (!preview && !keyPath.isNullOrBlank()) {
        signingConfigs.create("production") {
            storeFile = file(keyPath)
            storePassword = System.getenv("PACKFINDER_STORE_PASSWORD")
            keyAlias = System.getenv("PACKFINDER_KEY_ALIAS")
            keyPassword = System.getenv("PACKFINDER_KEY_PASSWORD")
        }
    }
    gradle.taskGraph.whenReady {
        if (!preview && keyPath.isNullOrBlank() && allTasks.any { it.project.path == ":app" && it.name.contains("Release") && (it.name.startsWith("assemble") || it.name.startsWith("bundle") || it.name.startsWith("package")) }) {
            throw GradleException("Release signing is not configured. Set PACKFINDER_KEYSTORE or explicitly request a local preview.")
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = false
            isShrinkResources = false
            signingConfig = if (preview) signingConfigs.getByName("debug") else signingConfigs.findByName("production")
        }
    }
}

flutter {
    source = "../.."
}

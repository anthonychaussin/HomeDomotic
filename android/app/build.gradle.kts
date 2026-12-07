import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

val mobileConfig = Properties().apply {
    val file = rootProject.file("mobile-config.properties")
    if (file.exists()) file.inputStream().use(::load)
}

android {
    namespace = "fr.homedomotic.mobile"
    compileSdk = 37

    defaultConfig {
        applicationId = "fr.homedomotic.mobile"
        minSdk = 26
        targetSdk = 36
        versionCode = 62
        versionName = "0.62.0"
        buildConfigField("String", "SUPABASE_URL", "\"${mobileConfig.getProperty("SUPABASE_URL", "https://YOUR_PROJECT.supabase.co")}\"")
        buildConfigField("String", "SUPABASE_PUBLISHABLE_KEY", "\"${mobileConfig.getProperty("SUPABASE_PUBLISHABLE_KEY", "sb_publishable_REPLACE_ME")}\"")
    }

    buildFeatures { buildConfig = true; compose = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2026.09.00")
    implementation(composeBom)
    implementation("androidx.activity:activity-compose:1.12.1")
    implementation("androidx.core:core-ktx:1.17.0")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("androidx.compose.ui:ui-tooling-preview")
    debugImplementation("androidx.compose.ui:ui-tooling")
}

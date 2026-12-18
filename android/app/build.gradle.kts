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
        versionCode = 64
        versionName = "0.64.0"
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
    testImplementation("junit:junit:4.13.2")
    // org.json réel : la version Android est un bouchon dans les tests JVM.
    testImplementation("org.json:json:20250517")
}

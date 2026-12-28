plugins {
    kotlin("jvm") version "2.0.21"
    id("org.jetbrains.kotlin.plugin.compose") version "2.0.21"
    id("org.jetbrains.kotlin.plugin.serialization") version "2.0.21"
    id("org.jetbrains.compose") version "1.7.3"
}

val app = file("../app/src/main/java/com/pcc/app").absolutePath
/** App files that only use Compose (no Android APIs) and are compiled here as they are. */
val shared = setOf("Theme.kt", "Dashboard.kt", "Components.kt", "Hud.kt", "DashboardGridView.kt", "WidgetLibrary.kt", "HoloMap.kt", "ClockCard.kt", "HudNav.kt","Meters.kt", "AuroraHologram.kt", "LessonDock.kt", "NoteGraphView.kt", "NotesView.kt", "BriefingView.kt", "SectionsKit.kt", "DayCards.kt", "PcOff.kt", "MailDialogs.kt", "SmartHomeSetup.kt", "SettingsKit.kt", "WidgetGauges.kt", "AuroraOsKit.kt", "BrowserScreen.kt", "PlanCard.kt", "ColorPicker.kt")

sourceSets {
    main {
        kotlin.srcDir("../core/src/main/kotlin")
        kotlin.srcDirs("$app/ui/theme", "$app/ui/components", "$app/features/home", "$app/features/smarthome", "$app/features/settings", "$app/features/jarvis", "$app/features/auroraos")
    }
}
tasks.withType<org.jetbrains.kotlin.gradle.tasks.KotlinCompile>().configureEach {
    exclude { f -> f.file.absolutePath.startsWith(app) && f.file.name !in shared }
}

dependencies {
    implementation(compose.desktop.currentOs)
    implementation(compose.material3)
    implementation(compose.materialIconsExtended)
    implementation("org.jetbrains.kotlinx:kotlinx-serialization-json:1.7.3")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-swing:1.9.0")
    testImplementation(kotlin("test"))
    testImplementation(compose.desktop.uiTestJUnit4)
}

tasks.test {
    // Screenshots of each scenario, uploaded by CI.
    systemProperty("shots", layout.buildDirectory.dir("shots").get().asFile.absolutePath)
    testLogging { showStandardStreams = true; events("passed", "failed"); exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL }
}

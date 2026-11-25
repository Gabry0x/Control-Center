// Desktop (Compose Multiplatform) UI tests of the Home dashboard: drag, resize, add/remove, window sizes.
// The dashboard code is compiled from the app's own sources, with small stand-ins for Android-only parts, so the
// tests run on any JVM without an emulator:  ./gradlew -p ui-tests test   (from android/)
pluginManagement { repositories { gradlePluginPortal(); mavenCentral(); google() } }
dependencyResolutionManagement { repositories { mavenCentral(); google() } }
rootProject.name = "dashboard-ui-tests"

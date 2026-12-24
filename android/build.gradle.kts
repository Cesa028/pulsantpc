buildscript {
    dependencies {
        // AGP 9 compila Kotlin da sé: si allinea la versione a quella del plugin Compose
        classpath("org.jetbrains.kotlin:kotlin-gradle-plugin:2.4.21")
    }
}
plugins {
    id("com.android.application") version "9.5.3" apply false
    id("org.jetbrains.kotlin.plugin.compose") version "2.4.21" apply false
}

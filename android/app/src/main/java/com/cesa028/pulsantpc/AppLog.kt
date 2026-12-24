package com.cesa028.pulsantpc

import android.content.Context
import java.io.File
import java.io.IOException
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Registro degli errori, solo sul telefono. Si copia da Informazioni o dal messaggio di errore. */
class AppLog(context: Context) {
    private val file = File(context.filesDir, "registro.txt")
    private var last = ""

    @Synchronized
    fun write(text: String) {
        // Durante i tentativi di ricollegamento lo stesso errore si ripete: basta una riga.
        if (text == last) return
        last = text
        try {
            if (file.length() > MAX_SIZE) file.writeText(file.readText().takeLast(MAX_SIZE / 2))
            file.appendText("${SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.ROOT).format(Date())} $text\n")
        } catch (_: IOException) { /* il registro non deve mai fermare l'app */ }
    }

    @Synchronized
    fun read(): String = "PulsantPC ${BuildConfig.VERSION_NAME}\n" + try {
        if (file.exists()) file.readText().takeLast(4_000) else "Nessun errore registrato."
    } catch (_: IOException) {
        "Registro non leggibile."
    }

    private companion object {
        const val MAX_SIZE = 64 * 1024
    }
}

package com.cesa028.pulsantpc

import android.graphics.Color
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.cesa028.pulsantpc.ui.AppScreens
import com.cesa028.pulsantpc.ui.PulsantTheme
import com.cesa028.pulsantpc.ui.isDark

class MainActivity : ComponentActivity() {
    private val model: MainViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (BuildConfig.DEBUG && savedInstanceState == null) intent.dataString?.let(model::pairWithQr)
        setContent {
            val state by model.state.collectAsStateWithLifecycle()
            val dark = isDark(state.preferences.theme)
            LaunchedEffect(dark) {
                val bars = if (dark) SystemBarStyle.dark(Color.TRANSPARENT) else SystemBarStyle.light(Color.TRANSPARENT, Color.TRANSPARENT)
                enableEdgeToEdge(bars, bars)
            }
            LaunchedEffect(state.preferences.keepScreenOn) {
                val flag = WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON
                if (state.preferences.keepScreenOn) window.addFlags(flag) else window.clearFlags(flag)
            }
            // La sfocatura esiste da Android 12. Chi usa il testo ad alto contrasto vuole superfici piene.
            val glassAvailable = remember { Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && Settings.Secure.getInt(contentResolver, "high_text_contrast_enabled", 0) == 0 }
            PulsantTheme(dark, glassAvailable && state.preferences.glass) {
                Surface(color = MaterialTheme.colorScheme.background) { AppScreens(state, model, glassAvailable) }
            }
        }
    }

    override fun onStart() {
        super.onStart()
        model.setActive(true)
    }

    override fun onStop() {
        // Ruotando lo schermo la connessione resta aperta.
        if (!isChangingConfigurations) model.setActive(false)
        super.onStop()
    }
}

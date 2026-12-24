package com.cesa028.pulsantpc.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import com.cesa028.pulsantpc.ThemeChoice

private val LocalPalette = staticCompositionLocalOf { LightPalette }

/** Colori del tema in uso. Vengono dai token comuni a telefono e PC (docs/design/tokens.json). */
val palette: Palette @Composable get() = LocalPalette.current

val PillShape = RoundedCornerShape(Radius.pill)
val CardShape = RoundedCornerShape(Radius.card)
val SmallShape = RoundedCornerShape(Radius.small)

/** Sopra l'immagine della fotocamera i colori non seguono il tema. */
object OnCamera {
    val background = DarkPalette.bg
    val panel = DarkPalette.bg.copy(alpha = 0.9f)
    val ink = DarkPalette.ink
    val frame = DarkPalette.primaryText
}

// I componenti Material (finestre, campi, interruttori) prendono i colori da qui.
private fun scheme(p: Palette) = (if (p.dark) darkColorScheme() else lightColorScheme()).copy(
    primary = p.primaryText, onPrimary = if (p.dark) DarkPalette.bg else Color.White,
    primaryContainer = p.primarySoft, onPrimaryContainer = p.ink, secondaryContainer = p.primarySoft, onSecondaryContainer = p.ink,
    background = p.bg, onBackground = p.ink, surface = p.bg, onSurface = p.ink, surfaceVariant = p.raised, onSurfaceVariant = p.inkMuted,
    surfaceContainerLowest = p.surface, surfaceContainerLow = p.surface, surfaceContainer = p.surface,
    surfaceContainerHigh = p.surface, surfaceContainerHighest = p.raised, surfaceTint = Color.Transparent,
    outline = p.control, outlineVariant = p.line, error = p.danger, onError = if (p.dark) DarkPalette.bg else Color.White,
    inverseSurface = p.raised, inverseOnSurface = p.ink, inversePrimary = p.primaryText
)

private val Type = Typography(
    displayMedium = TypeScale.number.copy(fontWeight = FontWeight.Bold, fontFeatureSettings = "tnum"),
    headlineLarge = TypeScale.title1.copy(fontWeight = FontWeight.Bold),
    headlineSmall = TypeScale.title2.copy(fontWeight = FontWeight.Bold),
    titleLarge = TypeScale.title3.copy(fontWeight = FontWeight.SemiBold),
    titleMedium = TypeScale.body.copy(fontWeight = FontWeight.SemiBold),
    bodyLarge = TypeScale.body, bodyMedium = TypeScale.small, bodySmall = TypeScale.caption,
    labelLarge = TypeScale.small.copy(fontWeight = FontWeight.SemiBold),
    labelMedium = TypeScale.caption.copy(fontWeight = FontWeight.SemiBold)
)

@Composable
fun isDark(choice: ThemeChoice) = when (choice) {
    ThemeChoice.SYSTEM -> isSystemInDarkTheme()
    ThemeChoice.LIGHT -> false
    ThemeChoice.DARK -> true
}

@Composable
fun PulsantTheme(dark: Boolean, glass: Boolean, content: @Composable () -> Unit) {
    val colors = if (dark) DarkPalette else LightPalette
    CompositionLocalProvider(LocalPalette provides colors, LocalGlass provides glass) {
        MaterialTheme(
            colorScheme = scheme(colors), typography = Type,
            shapes = Shapes(small = SmallShape, medium = CardShape, large = CardShape, extraLarge = RoundedCornerShape(Radius.large)),
            content = content
        )
    }
}

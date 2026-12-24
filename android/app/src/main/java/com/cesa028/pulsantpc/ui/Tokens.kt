// Generato da tools/design.py: modifica docs/design/tokens.json, non questo file
package com.cesa028.pulsantpc.ui

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Spazi, su griglia da 4. */
object Space {
    val xs = 4.dp
    val s = 8.dp
    val sm = 12.dp
    val m = 16.dp
    val ml = 20.dp
    val l = 24.dp
    val xl = 32.dp
    val xxl = 48.dp
}

/** Raggi degli angoli. */
object Radius {
    val small = 12.dp
    val card = 20.dp
    val large = 28.dp
    val pill = 999.dp
}

/** Misure dei componenti. */
object Sizes {
    val touch = 48.dp
    val button = 52.dp
    val icon = 24.dp
    val level = 44.dp
    val levelLarge = 72.dp
    val tile = 40.dp
    val content = 480.dp
    val twoPanes = 600.dp
}

/** Durate delle animazioni in millisecondi. */
object Motion {
    const val short = 160
    const val medium = 280
    const val long = 420
}

/** Caratteri: dimensione e altezza della riga. */
object TypeScale {
    val caption = TextStyle(fontSize = 12.sp, lineHeight = 16.sp)
    val small = TextStyle(fontSize = 14.sp, lineHeight = 20.sp)
    val body = TextStyle(fontSize = 16.sp, lineHeight = 24.sp)
    val title3 = TextStyle(fontSize = 20.sp, lineHeight = 28.sp)
    val title2 = TextStyle(fontSize = 24.sp, lineHeight = 32.sp)
    val title1 = TextStyle(fontSize = 32.sp, lineHeight = 40.sp)
    val number = TextStyle(fontSize = 56.sp, lineHeight = 64.sp)
}

class Palette(
    val dark: Boolean,
    val bg: Color,
    val surface: Color,
    val raised: Color,
    val track: Color,
    val ink: Color,
    val inkMuted: Color,
    val line: Color,
    val control: Color,
    val primary: Color,
    val onPrimary: Color,
    val primaryText: Color,
    val primarySoft: Color,
    val success: Color,
    val danger: Color,
    val warnInk: Color,
    val warnBg: Color,
    val info: Color,
    val glassSide: Color,
    val glassPage: Color,
    val glassCard: Color,
    val glassCardGlow: Color,
    val glassTint: Color,
    val glassBar: Color,
    val glassGlow: Color,
    val glassRimHigh: Color,
    val glassRimLow: Color,
    val glassRimEnd: Color,
    val glassScrim: Color
)

val LightPalette = Palette(
    dark = false,
    bg = Color(0xFFF2F2F7),
    surface = Color(0xFFFFFFFF),
    raised = Color(0xFFE5E5EA),
    track = Color(0xFFE5E5EA),
    ink = Color(0xFF000000),
    inkMuted = Color(0xFF505055),
    line = Color(0xFFD1D1D6),
    control = Color(0xFF85858B),
    primary = Color(0xFF0068D9),
    onPrimary = Color(0xFFFFFFFF),
    primaryText = Color(0xFF005FC7),
    primarySoft = Color(0xFFDCEBFD),
    success = Color(0xFF1B7A33),
    danger = Color(0xFFBF2018),
    warnInk = Color(0xFF6B4E00),
    warnBg = Color(0xFFFFF3C4),
    info = Color(0xFF0058B8),
    glassSide = Color(0xF4EBEBF0),
    glassPage = Color(0xD6F2F2F7),
    glassCard = Color(0xC7FFFFFF),
    glassCardGlow = Color(0xE6FFFFFF),
    glassTint = Color(0xB3FFFFFF),
    glassBar = Color(0xE6F9F9FB),
    glassGlow = Color(0x8CFFFFFF),
    glassRimHigh = Color(0xFFFFFFFF),
    glassRimLow = Color(0x12000000),
    glassRimEnd = Color(0xCCFFFFFF),
    glassScrim = Color(0x59000000)
)

val DarkPalette = Palette(
    dark = true,
    bg = Color(0xFF121214),
    surface = Color(0xFF212124),
    raised = Color(0xFF3A3A3D),
    track = Color(0xFF2C2C2E),
    ink = Color(0xFFFFFFFF),
    inkMuted = Color(0xFFBEBEC4),
    line = Color(0xFF3A3A3C),
    control = Color(0xFF8E8E93),
    primary = Color(0xFF0A72E8),
    onPrimary = Color(0xFFFFFFFF),
    primaryText = Color(0xFF6CB2FF),
    primarySoft = Color(0xFF1D3A5F),
    success = Color(0xFF30D158),
    danger = Color(0xFFFF8078),
    warnInk = Color(0xFFFFD60A),
    warnBg = Color(0xFF3A3205),
    info = Color(0xFF6CB2FF),
    glassSide = Color(0xE6242427),
    glassPage = Color(0xC4161618),
    glassCard = Color(0x992C2C2E),
    glassCardGlow = Color(0xA83C3C40),
    glassTint = Color(0x14FFFFFF),
    glassBar = Color(0xE01C1C1F),
    glassGlow = Color(0x10FFFFFF),
    glassRimHigh = Color(0x57FFFFFF),
    glassRimLow = Color(0x0EFFFFFF),
    glassRimEnd = Color(0x33FFFFFF),
    glassScrim = Color(0x99000000)
)

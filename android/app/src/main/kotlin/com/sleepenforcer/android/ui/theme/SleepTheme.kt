package com.sleepenforcer.android.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

/**
 * SleepEnforcer 深色低藍光護眼設計色票（對齊 design.md §6.1）。
 */
object SleepColors {
    val Background = Color(0xFF0B0D11)
    val CardSurface = Color(0xFF161A22)
    val CardBorder = Color(0xFF262C38)
    val InputSurface = Color(0xFF1E2430)

    val TextPrimary = Color(0xFFF2F4F8)
    val TextSecondary = Color(0xFF9BA4B5)
    val TextMuted = Color(0xFF6B7280)

    val Emerald = Color(0xFF4CC38A)
    val EmeraldContainer = Color(0x244CC38A)

    val Indigo = Color(0xFF6382FF)
    val IndigoContainer = Color(0x286382FF)

    val Amber = Color(0xFFFFC450)
    val AmberContainer = Color(0x26FFC450)
    val OnAmber = Color(0xFF1A1404)

    val CoralRed = Color(0xFFF87171)
    val CoralRedContainer = Color(0x26F87171)

    val PureBlack = Color(0xFF000000)
    val CountdownIvory = Color(0xFFFFF2D6)
}

private val SleepDarkColorScheme = darkColorScheme(
    primary = SleepColors.Indigo,
    onPrimary = Color(0xFF0A1024),
    primaryContainer = SleepColors.IndigoContainer,
    onPrimaryContainer = SleepColors.TextPrimary,
    secondary = SleepColors.Emerald,
    onSecondary = Color(0xFF062114),
    secondaryContainer = SleepColors.EmeraldContainer,
    onSecondaryContainer = SleepColors.Emerald,
    tertiary = SleepColors.Amber,
    onTertiary = SleepColors.OnAmber,
    tertiaryContainer = SleepColors.AmberContainer,
    onTertiaryContainer = SleepColors.Amber,
    background = SleepColors.Background,
    onBackground = SleepColors.TextPrimary,
    surface = SleepColors.CardSurface,
    onSurface = SleepColors.TextPrimary,
    surfaceVariant = SleepColors.InputSurface,
    onSurfaceVariant = SleepColors.TextSecondary,
    surfaceContainerLowest = SleepColors.Background,
    surfaceContainerLow = SleepColors.CardSurface,
    surfaceContainer = SleepColors.CardSurface,
    surfaceContainerHigh = SleepColors.InputSurface,
    surfaceContainerHighest = Color(0xFF252C3A),
    outline = SleepColors.CardBorder,
    outlineVariant = SleepColors.CardBorder,
    error = SleepColors.CoralRed,
    onError = Color(0xFF290909),
    errorContainer = SleepColors.CoralRedContainer,
    onErrorContainer = SleepColors.CoralRed
)

private val SleepTypography = Typography(
    headlineSmall = TextStyle(
        fontSize = 22.sp,
        lineHeight = 28.sp,
        fontWeight = FontWeight.Bold,
        color = SleepColors.TextPrimary
    ),
    titleLarge = TextStyle(
        fontSize = 18.sp,
        lineHeight = 24.sp,
        fontWeight = FontWeight.Bold,
        color = SleepColors.TextPrimary
    ),
    titleMedium = TextStyle(
        fontSize = 16.sp,
        lineHeight = 22.sp,
        fontWeight = FontWeight.SemiBold,
        color = SleepColors.TextPrimary
    ),
    bodyLarge = TextStyle(
        fontSize = 15.sp,
        lineHeight = 22.sp,
        fontWeight = FontWeight.Normal,
        color = SleepColors.TextPrimary
    ),
    bodyMedium = TextStyle(
        fontSize = 14.sp,
        lineHeight = 20.sp,
        fontWeight = FontWeight.Normal,
        color = SleepColors.TextSecondary
    ),
    bodySmall = TextStyle(
        fontSize = 12.sp,
        lineHeight = 18.sp,
        fontWeight = FontWeight.Normal,
        color = SleepColors.TextSecondary
    ),
    labelLarge = TextStyle(
        fontSize = 14.sp,
        lineHeight = 20.sp,
        fontWeight = FontWeight.SemiBold
    ),
    labelMedium = TextStyle(
        fontSize = 12.sp,
        lineHeight = 16.sp,
        fontWeight = FontWeight.SemiBold
    )
)

@Composable
fun SleepEnforcerTheme(
    content: @Composable () -> Unit
) {
    MaterialTheme(
        colorScheme = SleepDarkColorScheme,
        typography = SleepTypography,
        content = content
    )
}

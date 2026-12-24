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
 * SleepEnforcer 午夜質感統一設計色票（對標 design.md §3.1 與 BarneyDevSocial 參考圖）。
 * 保留既有語意別名常數以確保零破壞相容。
 */
object SleepColors {
    // 核心背景層次
    val BgMidnight = Color(0xFF0B0F1A)
    val BgAmbientIndigo = Color(0xFF0F1426)
    val BgLockPure = Color(0xFF000000)
    val BgLockCard = Color(0xFF070A12)

    // 卡片與輸入框層次
    val CardSurface = Color(0xFF13192B)
    val CardElevated = Color(0xFF171E38)
    val InputSurface = Color(0xFF0C1120)
    val CardBorder = Color(0xFF232D47)
    val CardBorderAccent = Color(0xFF384375)
    val Divider = Color(0xFF1E273E)

    // 雙主色（冰藍 ＋ 薰衣草紫）
    val IceBlue = Color(0xFF38BDF8)
    val IceBlueLight = Color(0xFF7DD3FC)
    val Lavender = Color(0xFF818CF8)
    val LavenderLight = Color(0xFFA5B4FC)

    // 文字層級
    val TextPrimary = Color(0xFFF8FAFC)
    val TextSecondary = Color(0xFF94A3B8)
    val TextMuted = Color(0xFF64748B)

    // 語意狀態膠囊（Pill）
    val PillActiveBg = Color(0xFF0E2922)
    val PillActiveBorder = Color(0xFF1B4D3E)
    val PillActiveText = Color(0xFF4ADE80)

    val PillLockBg = Color(0xFF2D141C)
    val PillLockBorder = Color(0xFF5A2433)
    val PillLockText = Color(0xFFFB7185)

    val PillWarnBg = Color(0xFF2A200E)
    val PillWarnBorder = Color(0xFF5C4518)
    val PillWarnText = Color(0xFFFBBF24)

    val PillInfoBg = Color(0xFF1B2240)
    val PillInfoBorder = Color(0xFF2D3860)
    val PillInfoText = Color(0xFFA5B4FC)

    // 左豎條摘要卡（對標 ig-card-2 底部）
    val CalloutBg = Color(0xFF0F1C2C)
    val CalloutBorder = Color(0xFF1E3550)
    val CalloutStripe = Color(0xFF38BDF8)

    // 遊戲血條（HP）獎勵色階（對齊 design.md §6.3）
    val HpEmeraldBright = Color(0xFF34D399)
    val HpFullStart = Color(0xFF22C55E)
    val HpFullEnd = Color(0xFF7DD3FC)

    // 向下相容別名
    val Background = BgMidnight
    val Emerald = PillActiveText
    val EmeraldContainer = PillActiveBg
    val Indigo = IceBlue
    val IndigoContainer = PillInfoBg
    val Amber = PillWarnText
    val AmberContainer = PillWarnBg
    val OnAmber = Color(0xFF1A1404)
    val CoralRed = PillLockText
    val CoralRedContainer = PillLockBg
    val PureBlack = BgLockPure
    val CountdownIvory = LavenderLight
}

private val SleepDarkColorScheme = darkColorScheme(
    primary = SleepColors.IceBlue,
    onPrimary = SleepColors.BgMidnight,
    primaryContainer = SleepColors.PillInfoBg,
    onPrimaryContainer = SleepColors.TextPrimary,
    secondary = SleepColors.Lavender,
    onSecondary = SleepColors.BgMidnight,
    secondaryContainer = SleepColors.PillActiveBg,
    onSecondaryContainer = SleepColors.PillActiveText,
    tertiary = SleepColors.PillWarnText,
    onTertiary = SleepColors.OnAmber,
    tertiaryContainer = SleepColors.PillWarnBg,
    onTertiaryContainer = SleepColors.PillWarnText,
    background = SleepColors.BgMidnight,
    onBackground = SleepColors.TextPrimary,
    surface = SleepColors.CardSurface,
    onSurface = SleepColors.TextPrimary,
    surfaceVariant = SleepColors.InputSurface,
    onSurfaceVariant = SleepColors.TextSecondary,
    surfaceContainerLowest = SleepColors.BgMidnight,
    surfaceContainerLow = SleepColors.CardSurface,
    surfaceContainer = SleepColors.CardSurface,
    surfaceContainerHigh = SleepColors.CardElevated,
    surfaceContainerHighest = SleepColors.PillInfoBg,
    outline = SleepColors.CardBorder,
    outlineVariant = SleepColors.Divider,
    error = SleepColors.PillLockText,
    onError = Color(0xFF290909),
    errorContainer = SleepColors.PillLockBg,
    onErrorContainer = SleepColors.PillLockText
)

private val SleepTypography = Typography(
    headlineSmall = TextStyle(
        fontSize = 22.sp,
        lineHeight = 28.sp,
        fontWeight = FontWeight.Bold,
        fontFeatureSettings = "tnum",
        color = SleepColors.TextPrimary
    ),
    titleLarge = TextStyle(
        fontSize = 18.sp,
        lineHeight = 24.sp,
        fontWeight = FontWeight.Bold,
        fontFeatureSettings = "tnum",
        color = SleepColors.TextPrimary
    ),
    titleMedium = TextStyle(
        fontSize = 15.sp,
        lineHeight = 22.sp,
        fontWeight = FontWeight.SemiBold,
        fontFeatureSettings = "tnum",
        color = SleepColors.TextPrimary
    ),
    bodyLarge = TextStyle(
        fontSize = 15.sp,
        lineHeight = 22.sp,
        fontWeight = FontWeight.Normal,
        fontFeatureSettings = "tnum",
        color = SleepColors.TextPrimary
    ),
    bodyMedium = TextStyle(
        fontSize = 14.sp,
        lineHeight = 20.sp,
        fontWeight = FontWeight.Normal,
        fontFeatureSettings = "tnum",
        color = SleepColors.TextSecondary
    ),
    bodySmall = TextStyle(
        fontSize = 12.sp,
        lineHeight = 18.sp,
        fontWeight = FontWeight.Normal,
        fontFeatureSettings = "tnum",
        color = SleepColors.TextSecondary
    ),
    labelLarge = TextStyle(
        fontSize = 14.sp,
        lineHeight = 20.sp,
        fontWeight = FontWeight.SemiBold,
        fontFeatureSettings = "tnum"
    ),
    labelMedium = TextStyle(
        fontSize = 12.sp,
        lineHeight = 16.sp,
        fontWeight = FontWeight.SemiBold,
        fontFeatureSettings = "tnum"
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

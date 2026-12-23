package com.sleepenforcer.android.guard

import android.content.Context
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.TypedValue
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.graphics.toColorInt
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.domain.CountdownFormatter
import com.sleepenforcer.domain.SleepGuardState

data class OverlayDisplayModel(
    val headline: String,
    val countdownHms: String,
    val subtitle: String,
    val isTestMode: Boolean
) {
    companion object {
        fun fromSnapshot(snapshot: LockRuntimeSnapshot): OverlayDisplayModel {
            return when (val state = snapshot.guardState) {
                is SleepGuardState.ScheduledLock -> OverlayDisplayModel(
                    headline = state.settings.reminderMessage,
                    countdownHms = CountdownFormatter.formatHms(state.remaining),
                    subtitle = "強制睡眠守護中（${state.settings.formatWindowRange()}）",
                    isTestMode = false
                )
                is SleepGuardState.TestLock -> OverlayDisplayModel(
                    headline = state.settings.reminderMessage,
                    countdownHms = CountdownFormatter.formatHms(state.remaining),
                    subtitle = "安全測試模式・倒數歸零後自動歸還控制權",
                    isTestMode = true
                )
                else -> OverlayDisplayModel(
                    headline = snapshot.settings.reminderMessage,
                    countdownHms = "00:00:00",
                    subtitle = "強制睡眠守護中（${snapshot.settings.formatWindowRange()}）",
                    isTestMode = false
                )
            }
        }
    }
}

/**
 * 純原生 View 建構的全螢幕純黑覆蓋層控制器（不依賴非 Activity Compose lifecycle，極致穩定零洩漏）。
 * - 支援 TYPE_ACCESSIBILITY_OVERLAY（主覆蓋層）與 TYPE_APPLICATION_OVERLAY（備援覆蓋層）。
 * - 嚴格不設 FLAG_KEEP_SCREEN_ON，讓 OLED 螢幕自然息屏護眼。
 * - 不提供任何退出、關閉或跳過按鈕；遇來電/鬧鐘/鎖屏可透過 temporarilyHide() 瞬間移出不阻擋操作。
 */
class OverlayShieldController(
    private val windowContext: Context,
    private val windowType: Int
) {
    private val windowManager: WindowManager =
        windowContext.getSystemService(WindowManager::class.java)
    private val mainHandler = Handler(Looper.getMainLooper())

    private var rootView: ShieldRootFrameLayout? = null
    private var statusBadgeView: TextView? = null
    private var statusBadgeBg: GradientDrawable? = null
    private var headlineView: TextView? = null
    private var countdownView: TextView? = null
    private var subtitleView: TextView? = null
    private var badgeStrokePx: Int = 1

    @Volatile
    private var isAttached: Boolean = false

    val isShowing: Boolean
        get() = isAttached

    fun showOrUpdate(model: OverlayDisplayModel) {
        runOnMain {
            if (windowType == WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY &&
                !Settings.canDrawOverlays(windowContext)
            ) {
                return@runOnMain
            }

            if (!isAttached || rootView == null) {
                attachViewInternal()
            }

            if (isAttached) {
                bindModelInternal(model)
            }
        }
    }

    /**
     * 暫時讓開覆蓋層（例如來電響鈴、緊急撥號、系統鬧鐘或 Keyguard 鎖屏）。
     * 直接自 WindowManager 移除以確保 100% 不搶奪底層焦點或觸控手勢。
     */
    fun temporarilyHide() {
        detach()
    }

    fun detach() {
        runOnMain {
            val view = rootView ?: return@runOnMain
            if (isAttached) {
                try {
                    windowManager.removeViewImmediate(view)
                } catch (_: IllegalArgumentException) {
                    // 視窗已不在 WindowManager，忽略
                } catch (_: WindowManager.BadTokenException) {
                    // 服務 token 已失效，忽略
                } catch (_: Exception) {
                    // 防禦性吞掉避免鎖定釋放時崩潰
                }
            }
            isAttached = false
            rootView = null
            statusBadgeView = null
            statusBadgeBg = null
            headlineView = null
            countdownView = null
            subtitleView = null
        }
    }

    private fun attachViewInternal() {
        val container = buildShieldView()
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.MATCH_PARENT,
            windowType,
            WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or
                WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
            PixelFormat.OPAQUE
        ).apply {
            gravity = Gravity.CENTER
            layoutInDisplayCutoutMode =
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
        }

        try {
            windowManager.addView(container, params)
            rootView = container
            isAttached = true
        } catch (_: WindowManager.BadTokenException) {
            isAttached = false
            rootView = null
        } catch (_: SecurityException) {
            isAttached = false
            rootView = null
        } catch (_: IllegalArgumentException) {
            isAttached = false
            rootView = null
        }
    }

    private fun bindModelInternal(model: OverlayDisplayModel) {
        val bgColor = if (model.isTestMode) PILL_WARN_BG else PILL_LOCK_BG
        val borderColor = if (model.isTestMode) PILL_WARN_BORDER else PILL_LOCK_BORDER
        val textColor = if (model.isTestMode) PILL_WARN_TEXT else PILL_LOCK_TEXT
        val label = if (model.isTestMode) LABEL_TEST else LABEL_LOCKED

        statusBadgeBg?.setColor(bgColor)
        statusBadgeBg?.setStroke(badgeStrokePx, borderColor)
        statusBadgeView?.apply {
            text = label
            setTextColor(textColor)
            visibility = View.VISIBLE
        }
        headlineView?.text = model.headline
        countdownView?.text = model.countdownHms
        subtitleView?.text = model.subtitle
    }

    private fun buildShieldView(): ShieldRootFrameLayout {
        val density = windowContext.resources.displayMetrics.density
        fun dp(value: Int): Int = (value * density).toInt()
        badgeStrokePx = dp(1).coerceAtLeast(1)

        val root = ShieldRootFrameLayout(windowContext).apply {
            setBackgroundColor(Color.BLACK)
            isClickable = true
            isFocusable = true
            isFocusableInTouchMode = true
        }

        val contentColumn = LinearLayout(windowContext).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER
            layoutParams = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT
            )
            setPadding(dp(28), dp(48), dp(28), dp(48))
        }

        ViewCompat.setOnApplyWindowInsetsListener(contentColumn) { view, insets ->
            val safe = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            view.setPadding(
                dp(28) + safe.left,
                dp(40) + safe.top,
                dp(28) + safe.right,
                dp(40) + safe.bottom
            )
            insets
        }

        val badgeBackground = GradientDrawable().apply {
            setColor(PILL_LOCK_BG)
            setStroke(badgeStrokePx, PILL_LOCK_BORDER)
            cornerRadius = dp(999).toFloat()
        }
        val badge = TextView(windowContext).apply {
            text = LABEL_LOCKED
            setTextColor(PILL_LOCK_TEXT)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            background = badgeBackground
            setPadding(dp(16), dp(7), dp(16), dp(7))
            gravity = Gravity.CENTER
            visibility = View.VISIBLE
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply {
                bottomMargin = dp(28)
            }
        }

        val headline = TextView(windowContext).apply {
            setTextColor(TEXT_PRIMARY)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 34f)
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply {
                bottomMargin = dp(22)
            }
        }

        val countdown = TextView(windowContext).apply {
            setTextColor(LAVENDER_LIGHT)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 56f)
            setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
            fontFeatureSettings = "tnum"
            maxLines = 1
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply {
                bottomMargin = dp(20)
            }
        }

        val subtitle = TextView(windowContext).apply {
            setTextColor(TEXT_SECONDARY)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            ).apply {
                bottomMargin = dp(48)
            }
        }

        val safetyHint = TextView(windowContext).apply {
            text = "來電、緊急撥號與系統鬧鐘可正常使用"
            setTextColor(TEXT_MUTED)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
            gravity = Gravity.CENTER
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            )
        }

        contentColumn.addView(badge)
        contentColumn.addView(headline)
        contentColumn.addView(countdown)
        contentColumn.addView(subtitle)
        contentColumn.addView(safetyHint)
        root.addView(contentColumn)

        statusBadgeView = badge
        statusBadgeBg = badgeBackground
        headlineView = headline
        countdownView = countdown
        subtitleView = subtitle

        return root
    }

    private fun runOnMain(block: () -> Unit) {
        if (Looper.myLooper() == Looper.getMainLooper()) {
            block()
        } else {
            mainHandler.post(block)
        }
    }

    private class ShieldRootFrameLayout(context: Context) : FrameLayout(context) {
        override fun dispatchKeyEvent(event: KeyEvent): Boolean {
            if (event.keyCode == KeyEvent.KEYCODE_BACK ||
                event.keyCode == KeyEvent.KEYCODE_APP_SWITCH
            ) {
                return true
            }
            return super.dispatchKeyEvent(event)
        }
    }

    companion object {
        private const val LABEL_LOCKED = "● 霸屏鎖定中"
        private const val LABEL_TEST = "● 測試模式 · 倒數結束自動還原"
        private val PILL_LOCK_BG = "#2D141C".toColorInt()
        private val PILL_LOCK_BORDER = "#5A2433".toColorInt()
        private val PILL_LOCK_TEXT = "#FB7185".toColorInt()
        private val PILL_WARN_BG = "#2A200E".toColorInt()
        private val PILL_WARN_BORDER = "#5C4518".toColorInt()
        private val PILL_WARN_TEXT = "#FBBF24".toColorInt()
        private val TEXT_PRIMARY = "#F8FAFC".toColorInt()
        private val TEXT_SECONDARY = "#94A3B8".toColorInt()
        private val TEXT_MUTED = "#64748B".toColorInt()
        private val LAVENDER_LIGHT = "#A5B4FC".toColorInt()
    }
}

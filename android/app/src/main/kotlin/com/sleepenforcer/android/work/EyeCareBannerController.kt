package com.sleepenforcer.android.work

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
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.graphics.toColorInt
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import com.sleepenforcer.android.platform.NotificationHelper

data class EyeCareBannerModel(
    val title: String,
    val countdownText: String,
    val isPreBreakWarning: Boolean,
    val isPreview: Boolean,
    val remainingSeconds: Int
)

/**
 * 不搶焦點之底部正中央護眼懸浮膠囊控制器（design.md §3.3 D & §7.2 C）。
 *
 * - 優先採用 `TYPE_ACCESSIBILITY_OVERLAY`（若無障礙服務已連線），否則退用 `TYPE_APPLICATION_OVERLAY`。
 * - 嚴格固定 `Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL`，避開 `navigationBars` + `displayCutout` insets `16dp`。
 * - 設 `FLAG_NOT_FOCUSABLE or FLAG_NOT_TOUCH_MODAL` 確保不搶奪觸控與鍵盤焦點。
 * - 若無覆蓋權限或系統拒絕 addView，安全降級為 `NotificationHelper.CHANNEL_WORK_CARE` 靜音通知。
 */
class EyeCareBannerController(
    context: Context,
    private val notificationHelper: NotificationHelper,
    private val onDismissClicked: () -> Unit
) {
    private val appContext: Context = context.applicationContext
    private val mainHandler = Handler(Looper.getMainLooper())

    @Volatile
    private var accessibilityOverlayContext: Context? = null

    private var activeWindowManager: WindowManager? = null
    private var activeWindowType: Int = 0
    private var rootView: View? = null
    private var stripeView: View? = null
    private var titleView: TextView? = null
    private var countdownView: TextView? = null
    private var usingNotificationFallback: Boolean = false

    fun attachAccessibilityContext(context: Context?) {
        runOnMain {
            if (accessibilityOverlayContext !== context) {
                if (rootView != null) {
                    detachWindowLocked()
                }
                accessibilityOverlayContext = context
            }
        }
    }

    fun showOrUpdate(model: EyeCareBannerModel) {
        runOnMain {
            val targetContext = accessibilityOverlayContext
            val targetWindowType = if (targetContext != null) {
                WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY
            } else if (runCatching { Settings.canDrawOverlays(appContext) }.getOrDefault(false)) {
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
            } else {
                0
            }

            if (targetWindowType == 0) {
                detachWindowLocked()
                usingNotificationFallback = true
                notificationHelper.showEyeCareFallbackNotification(model.remainingSeconds)
                return@runOnMain
            }

            val hostContext = targetContext ?: appContext
            if (rootView == null || activeWindowType != targetWindowType) {
                detachWindowLocked()
                val attached = attachBannerWindowLocked(hostContext, targetWindowType)
                if (!attached) {
                    usingNotificationFallback = true
                    notificationHelper.showEyeCareFallbackNotification(model.remainingSeconds)
                    return@runOnMain
                }
            }

            if (usingNotificationFallback) {
                usingNotificationFallback = false
                notificationHelper.cancelEyeCareFallbackNotification()
            }
            bindModelLocked(hostContext, model)
        }
    }

    fun hide() {
        runOnMain {
            detachWindowLocked()
            if (usingNotificationFallback) {
                usingNotificationFallback = false
                notificationHelper.cancelEyeCareFallbackNotification()
            }
        }
    }

    private fun attachBannerWindowLocked(hostContext: Context, windowType: Int): Boolean {
        val manager = runCatching {
            hostContext.getSystemService(WindowManager::class.java)
        }.getOrNull() ?: return false

        val density = hostContext.resources.displayMetrics.density
        fun dp(v: Int): Int = (v * density).toInt()

        val view = buildBannerView(hostContext, ::dp)
        val safeBottomInset = resolveBottomSafeInsetPx(manager)
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            windowType,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL or
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
            y = safeBottomInset + dp(BOTTOM_MARGIN_DP)
            layoutInDisplayCutoutMode =
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
        }

        return try {
            manager.addView(view, params)
            activeWindowManager = manager
            activeWindowType = windowType
            rootView = view
            ViewCompat.setOnApplyWindowInsetsListener(view) { _, insets ->
                val safe = insets.getInsets(
                    WindowInsetsCompat.Type.navigationBars() or
                        WindowInsetsCompat.Type.displayCutout()
                )
                val targetY = safe.bottom + dp(BOTTOM_MARGIN_DP)
                if (params.y != targetY && rootView === view) {
                    params.y = targetY
                    runCatching { manager.updateViewLayout(view, params) }
                }
                insets
            }
            true
        } catch (_: WindowManager.BadTokenException) {
            false
        } catch (_: SecurityException) {
            false
        } catch (_: IllegalArgumentException) {
            false
        }
    }

    private fun resolveBottomSafeInsetPx(manager: WindowManager): Int {
        return runCatching {
            val insets = manager.currentWindowMetrics.windowInsets.getInsets(
                WindowInsets.Type.navigationBars() or WindowInsets.Type.displayCutout()
            )
            insets.bottom
        }.getOrDefault(0)
    }

    private fun buildBannerView(hostContext: Context, dp: (Int) -> Int): View {
        val container = LinearLayout(hostContext).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            elevation = dp(8).toFloat()
            setPadding(dp(0), dp(0), dp(10), dp(0))
        }

        val stripe = View(hostContext).apply {
            layoutParams = LinearLayout.LayoutParams(dp(4), dp(44)).apply {
                marginEnd = dp(12)
            }
        }

        val textColumn = LinearLayout(hostContext).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(0, dp(8), dp(12), dp(8))
            layoutParams = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT,
                ViewGroup.LayoutParams.WRAP_CONTENT
            )
        }

        val title = TextView(hostContext).apply {
            setTextColor(COLOR_TEXT_PRIMARY.toColorInt())
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            maxLines = 1
        }

        val countdown = TextView(hostContext).apply {
            setTextColor(COLOR_ICE_BLUE_LIGHT.toColorInt())
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
            typeface = Typeface.MONOSPACE
            fontFeatureSettings = "tnum"
            maxLines = 1
        }

        textColumn.addView(title)
        textColumn.addView(countdown)

        val dismissButton = TextView(hostContext).apply {
            text = "收起"
            setTextColor(COLOR_TEXT_SECONDARY.toColorInt())
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            gravity = Gravity.CENTER
            setPadding(dp(10), dp(6), dp(10), dp(6))
            background = GradientDrawable().apply {
                setColor(COLOR_INPUT_SURFACE.toColorInt())
                setStroke(dp(1), COLOR_CARD_BORDER.toColorInt())
                cornerRadius = dp(8).toFloat()
            }
            setOnClickListener { onDismissClicked() }
        }

        container.addView(stripe)
        container.addView(textColumn)
        container.addView(dismissButton)

        stripeView = stripe
        titleView = title
        countdownView = countdown
        return container
    }

    private fun bindModelLocked(hostContext: Context, model: EyeCareBannerModel) {
        val density = hostContext.resources.displayMetrics.density
        fun dp(v: Int): Int = (v * density).toInt()

        val bgColor = if (model.isPreBreakWarning) COLOR_WARN_BG else COLOR_CARD_SURFACE
        val borderColor = if (model.isPreBreakWarning) COLOR_WARN_BORDER else COLOR_CARD_BORDER
        val stripeColor = if (model.isPreBreakWarning) COLOR_WARN_TEXT else COLOR_ICE_BLUE
        val countdownColor = if (model.isPreBreakWarning) COLOR_WARN_TEXT else COLOR_ICE_BLUE_LIGHT

        rootView?.background = GradientDrawable().apply {
            setColor(bgColor.toColorInt())
            setStroke(dp(1), borderColor.toColorInt())
            cornerRadius = dp(12).toFloat()
        }
        stripeView?.background = GradientDrawable().apply {
            setColor(stripeColor.toColorInt())
            cornerRadii = floatArrayOf(
                dp(12).toFloat(), dp(12).toFloat(),
                0f, 0f,
                0f, 0f,
                dp(12).toFloat(), dp(12).toFloat()
            )
        }
        titleView?.text = model.title
        countdownView?.apply {
            text = model.countdownText
            setTextColor(countdownColor.toColorInt())
        }
    }

    private fun detachWindowLocked() {
        val view = rootView
        val manager = activeWindowManager
        rootView = null
        activeWindowManager = null
        activeWindowType = 0
        stripeView = null
        titleView = null
        countdownView = null
        if (view != null && manager != null) {
            runCatching { manager.removeViewImmediate(view) }
        }
    }

    private fun runOnMain(block: () -> Unit) {
        if (Looper.myLooper() == Looper.getMainLooper()) {
            block()
        } else {
            mainHandler.post(block)
        }
    }

    companion object {
        private const val BOTTOM_MARGIN_DP = 16
        private const val COLOR_CARD_SURFACE = "#13192B"
        private const val COLOR_CARD_BORDER = "#232D47"
        private const val COLOR_INPUT_SURFACE = "#0C1120"
        private const val COLOR_ICE_BLUE = "#38BDF8"
        private const val COLOR_ICE_BLUE_LIGHT = "#7DD3FC"
        private const val COLOR_TEXT_PRIMARY = "#F8FAFC"
        private const val COLOR_TEXT_SECONDARY = "#94A3B8"
        private const val COLOR_WARN_BG = "#2A200E"
        private const val COLOR_WARN_BORDER = "#5C4518"
        private const val COLOR_WARN_TEXT = "#FBBF24"

        // 保留 Color 引用避免 Unused Import 警告
        @Suppress("unused")
        private const val TRANSPARENT_COLOR = Color.TRANSPARENT
    }
}

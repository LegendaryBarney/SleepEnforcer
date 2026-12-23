package com.sleepenforcer.android.ui.components

import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.MultiFormatReader
import com.google.zxing.NotFoundException
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.domain.sync.QrParseError
import com.sleepenforcer.domain.sync.QrParseResult
import com.sleepenforcer.domain.sync.QrPayloadParser
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/**
 * 離線 CameraX (1.5.2) + ZXing core (3.5.3) QR Code 掃描對話框。
 * - 零 GMS、零 ML Kit、零網路依賴、零 `camera-video`。
 * - 嚴禁記錄或輸出 QR URI／一次性密鑰。
 * - 關閉或辨識成功立即釋放相機資源與執行緒池。
 */
@Composable
fun QrScannerDialog(
    onValidQrScanned: (String) -> Unit,
    onDismiss: () -> Unit,
    onSwitchToManualPin: () -> Unit
) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current

    var cameraErrorText by remember { mutableStateOf<String?>(null) }
    var scanHintError by remember { mutableStateOf<String?>(null) }
    val scanConsumed = remember { AtomicBoolean(false) }

    val previewView = remember {
        PreviewView(context).apply {
            scaleType = PreviewView.ScaleType.FILL_CENTER
        }
    }
    val analysisExecutor = remember { Executors.newSingleThreadExecutor() }
    val reader = remember {
        MultiFormatReader().apply {
            setHints(
                mapOf(
                    DecodeHintType.POSSIBLE_FORMATS to listOf(BarcodeFormat.QR_CODE),
                    DecodeHintType.TRY_HARDER to true
                )
            )
        }
    }

    DisposableEffect(lifecycleOwner) {
        var boundProvider: ProcessCameraProvider? = null
        val providerFuture = ProcessCameraProvider.getInstance(context)

        providerFuture.addListener(
            {
                try {
                    if (scanConsumed.get()) return@addListener
                    val provider = providerFuture.get()
                    if (scanConsumed.get()) return@addListener
                    boundProvider = provider

                    val selector = when {
                        provider.hasCamera(CameraSelector.DEFAULT_BACK_CAMERA) ->
                            CameraSelector.DEFAULT_BACK_CAMERA
                        provider.hasCamera(CameraSelector.DEFAULT_FRONT_CAMERA) ->
                            CameraSelector.DEFAULT_FRONT_CAMERA
                        else -> null
                    }

                    if (selector == null) {
                        cameraErrorText = "此裝置未偵測到可用相機硬體，請改用手動輸入 6 位數配對碼。"
                        return@addListener
                    }

                    val preview = Preview.Builder().build().also {
                        it.surfaceProvider = previewView.surfaceProvider
                    }

                    val analyzer = ImageAnalysis.Builder()
                        .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                        .build()
                        .also { imageAnalysis ->
                            imageAnalysis.setAnalyzer(analysisExecutor) { imageProxy ->
                                processQrFrame(
                                    imageProxy = imageProxy,
                                    reader = reader,
                                    scanConsumed = scanConsumed,
                                    onValid = { validRaw ->
                                        ContextCompat.getMainExecutor(context).execute {
                                            runCatching { provider.unbindAll() }
                                            onValidQrScanned(validRaw)
                                        }
                                    },
                                    onInvalid = { friendlyMessage ->
                                        ContextCompat.getMainExecutor(context).execute {
                                            scanHintError = friendlyMessage
                                        }
                                    }
                                )
                            }
                        }

                    provider.unbindAll()
                    provider.bindToLifecycle(lifecycleOwner, selector, preview, analyzer)
                } catch (_: Exception) {
                    cameraErrorText = "無法啟動相機掃描（可能缺乏硬體或遭系統限制），請改用手動 6 位數配對碼。"
                }
            },
            ContextCompat.getMainExecutor(context)
        )

        onDispose {
            scanConsumed.set(true)
            runCatching { boundProvider?.unbindAll() }
            runCatching { analysisExecutor.shutdownNow() }
        }
    }

    Dialog(
        onDismissRequest = onDismiss,
        properties = DialogProperties(usePlatformDefaultWidth = false)
    ) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .background(SleepColors.BgMidnight)
                .windowInsetsPadding(WindowInsets.safeDrawing)
                .padding(20.dp),
            contentAlignment = Alignment.Center
        ) {
            Column(
                modifier = Modifier
                    .widthIn(max = 520.dp)
                    .fillMaxWidth(),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(14.dp)
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(
                        text = "掃描配對 QR Code",
                        color = SleepColors.TextPrimary,
                        fontSize = 18.sp,
                        fontWeight = FontWeight.Bold
                    )
                    SemanticPill(
                        text = "離線辨識",
                        bgColor = SleepColors.PillInfoBg,
                        borderColor = SleepColors.PillInfoBorder,
                        textColor = SleepColors.IceBlueLight,
                        showDot = true
                    )
                }

                if (cameraErrorText != null) {
                    MidnightCard(borderColor = SleepColors.PillWarnBorder) {
                        Text(
                            text = cameraErrorText.orEmpty(),
                            color = SleepColors.PillWarnText,
                            fontSize = 14.sp,
                            lineHeight = 20.sp
                        )
                        Spacer(modifier = Modifier.height(14.dp))
                        Button(
                            onClick = onSwitchToManualPin,
                            modifier = Modifier.fillMaxWidth(),
                            shape = RoundedCornerShape(10.dp),
                            colors = ButtonDefaults.buttonColors(
                                containerColor = SleepColors.Lavender,
                                contentColor = SleepColors.BgMidnight
                            )
                        ) {
                            Text("改用手動 6 位數配對碼", fontWeight = FontWeight.Bold)
                        }
                    }
                } else {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(340.dp)
                            .clip(RoundedCornerShape(16.dp))
                            .background(SleepColors.BgLockPure),
                        contentAlignment = Alignment.Center
                    ) {
                        AndroidView(
                            factory = { previewView },
                            modifier = Modifier.fillMaxSize()
                        )
                        ViewfinderBrackets(
                            modifier = Modifier.size(210.dp)
                        )
                    }

                    Text(
                        text = "請對準電腦端 SleepEnforcer「裝置同步」分頁的 QR Code",
                        color = SleepColors.TextSecondary,
                        fontSize = 13.sp,
                        textAlign = TextAlign.Center
                    )

                    if (!scanHintError.isNullOrBlank()) {
                        Surface(
                            modifier = Modifier.fillMaxWidth(),
                            shape = RoundedCornerShape(10.dp),
                            color = SleepColors.PillWarnBg,
                            border = BorderStroke(1.dp, SleepColors.PillWarnBorder)
                        ) {
                            Text(
                                text = scanHintError.orEmpty(),
                                color = SleepColors.PillWarnText,
                                fontSize = 13.sp,
                                textAlign = TextAlign.Center,
                                modifier = Modifier.padding(horizontal = 12.dp, vertical = 10.dp)
                            )
                        }
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    OutlinedButton(
                        onClick = onSwitchToManualPin,
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(12.dp),
                        border = BorderStroke(1.dp, SleepColors.CardBorderAccent),
                        colors = ButtonDefaults.outlinedButtonColors(
                            containerColor = SleepColors.CardSurface,
                            contentColor = SleepColors.LavenderLight
                        )
                    ) {
                        Text("手動配對碼", fontWeight = FontWeight.SemiBold)
                    }
                    OutlinedButton(
                        onClick = onDismiss,
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(12.dp),
                        border = BorderStroke(1.dp, SleepColors.CardBorder),
                        colors = ButtonDefaults.outlinedButtonColors(
                            containerColor = SleepColors.InputSurface,
                            contentColor = SleepColors.TextSecondary
                        )
                    ) {
                        Text("取消掃描", fontWeight = FontWeight.SemiBold)
                    }
                }
            }
        }
    }
}

@Composable
private fun ViewfinderBrackets(modifier: Modifier = Modifier) {
    val bracketColor = SleepColors.IceBlue
    Canvas(modifier = modifier) {
        val len = 28.dp.toPx()
        val stroke = 3.dp.toPx()
        val w = size.width
        val h = size.height

        // Top-left
        drawLine(bracketColor, Offset(0f, 0f), Offset(len, 0f), strokeWidth = stroke, cap = StrokeCap.Round)
        drawLine(bracketColor, Offset(0f, 0f), Offset(0f, len), strokeWidth = stroke, cap = StrokeCap.Round)
        // Top-right
        drawLine(bracketColor, Offset(w - len, 0f), Offset(w, 0f), strokeWidth = stroke, cap = StrokeCap.Round)
        drawLine(bracketColor, Offset(w, 0f), Offset(w, len), strokeWidth = stroke, cap = StrokeCap.Round)
        // Bottom-left
        drawLine(bracketColor, Offset(0f, h - len), Offset(0f, h), strokeWidth = stroke, cap = StrokeCap.Round)
        drawLine(bracketColor, Offset(0f, h), Offset(len, h), strokeWidth = stroke, cap = StrokeCap.Round)
        // Bottom-right
        drawLine(bracketColor, Offset(w - len, h), Offset(w, h), strokeWidth = stroke, cap = StrokeCap.Round)
        drawLine(bracketColor, Offset(w, h - len), Offset(w, h), strokeWidth = stroke, cap = StrokeCap.Round)
    }
}

private fun processQrFrame(
    imageProxy: ImageProxy,
    reader: MultiFormatReader,
    scanConsumed: AtomicBoolean,
    onValid: (String) -> Unit,
    onInvalid: (String) -> Unit
) {
    try {
        if (scanConsumed.get()) return
        val plane = imageProxy.planes.firstOrNull() ?: return
        val width = imageProxy.width
        val height = imageProxy.height
        val rowStride = plane.rowStride
        val pixelStride = plane.pixelStride
        val buffer = plane.buffer
        buffer.rewind()

        val luma = ByteArray(width * height)
        if (rowStride == width && pixelStride == 1 && buffer.remaining() >= luma.size) {
            buffer.get(luma)
        } else {
            val rowBytes = ByteArray(rowStride)
            var dstOffset = 0
            for (row in 0 until height) {
                val readLen = minOf(rowStride, buffer.remaining())
                if (readLen <= 0) break
                buffer.get(rowBytes, 0, readLen)
                if (pixelStride == 1) {
                    val copyLen = minOf(width, readLen)
                    System.arraycopy(rowBytes, 0, luma, dstOffset, copyLen)
                } else {
                    for (col in 0 until width) {
                        val srcIdx = col * pixelStride
                        if (srcIdx < readLen) {
                            luma[dstOffset + col] = rowBytes[srcIdx]
                        }
                    }
                }
                dstOffset += width
            }
        }

        val source = PlanarYUVLuminanceSource(
            luma,
            width,
            height,
            0,
            0,
            width,
            height,
            false
        )
        val bitmap = BinaryBitmap(HybridBinarizer(source))
        val rawText = try {
            reader.decodeWithState(bitmap).text
        } catch (_: NotFoundException) {
            return
        } finally {
            reader.reset()
        }

        if (rawText.isNullOrBlank()) return

        when (val parsed = QrPayloadParser.parse(raw = rawText, nowEpochMs = System.currentTimeMillis())) {
            is QrParseResult.Success -> {
                // 清除記憶體內解析副本，絕不寫 log
                parsed.payload.tempPairKey.fill(0)
                if (scanConsumed.compareAndSet(false, true)) {
                    onValid(rawText)
                }
            }

            is QrParseResult.Failure -> {
                onInvalid(mapQrScanError(parsed.error))
            }
        }
    } catch (_: Exception) {
        // 防禦性忽略單幀解碼異常，持續掃描下一幀
    } finally {
        imageProxy.close()
    }
}

private fun mapQrScanError(error: QrParseError): String = when (error) {
    QrParseError.Expired -> "此 QR Code 已過期，請在電腦端重新產生配對碼後再掃描"
    QrParseError.NonPrivateIp -> "偵測到非區網 IP，請確認電腦與手機連在同一個 Wi-Fi"
    QrParseError.UnsupportedVersion -> "不是支援的 SleepEnforcer 配對 QR Code"
    else -> "QR Code 格式不正確，請重新對準電腦端配對碼或改用手動輸入"
}

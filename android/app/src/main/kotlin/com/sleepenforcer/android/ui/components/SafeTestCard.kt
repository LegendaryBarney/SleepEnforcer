package com.sleepenforcer.android.ui.components

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.platform.PermissionItemStatus
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.domain.SleepSettings

/**
 * 安全一鍵測試霸屏卡：提供 10 / 15 / 30 秒即時驗證，免等半夜。
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SafeTestCard(
    selectedTestSeconds: Int,
    onSelectTestSeconds: (Int) -> Unit,
    onRequestRunTest: () -> Unit,
    modifier: Modifier = Modifier
) {
    Card(
        modifier = modifier.fillMaxWidth(),
        shape = RoundedCornerShape(16.dp),
        colors = CardDefaults.cardColors(containerColor = SleepColors.CardSurface),
        border = BorderStroke(1.dp, SleepColors.PillWarnBorder)
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "安全一鍵測試霸屏",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary
                )
                SemanticPill(
                    text = "自動還原",
                    bgColor = SleepColors.PillWarnBg,
                    borderColor = SleepColors.PillWarnBorder,
                    textColor = SleepColors.PillWarnText,
                    showDot = true
                )
            }
            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "免等半夜，立即驗證黑屏鎖定、防切出與倒數自動歸還（若已開啟鎖屏自動靜音，將一併驗證暫時靜音媒體聲道並於結束後自動恢復原音量，來電與鬧鐘完全不受影響）",
                style = MaterialTheme.typography.bodyMedium,
                color = SleepColors.TextSecondary
            )

            Spacer(modifier = Modifier.height(14.dp))

            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                SleepSettings.TEST_DURATION_OPTIONS_SECONDS.forEach { seconds ->
                    FilterChip(
                        selected = selectedTestSeconds == seconds,
                        onClick = { onSelectTestSeconds(seconds) },
                        label = { Text("$seconds 秒") },
                        colors = FilterChipDefaults.filterChipColors(
                            containerColor = SleepColors.InputSurface,
                            labelColor = SleepColors.TextSecondary,
                            selectedContainerColor = SleepColors.AmberContainer,
                            selectedLabelColor = SleepColors.Amber
                        )
                    )
                }
            }

            Spacer(modifier = Modifier.height(10.dp))
            CalloutStrip(
                text = "測試模式絕不會觸發同步 LockAlign 影響電腦，請安心驗證黑屏覆蓋與自動還原。",
                stripeColor = SleepColors.PillWarnText,
                bgColor = SleepColors.PillWarnBg,
                borderColor = SleepColors.PillWarnBorder,
                textColor = SleepColors.TextSecondary
            )

            Spacer(modifier = Modifier.height(14.dp))

            Button(
                onClick = onRequestRunTest,
                modifier = Modifier
                    .fillMaxWidth()
                    .height(48.dp),
                shape = RoundedCornerShape(12.dp),
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.Amber,
                    contentColor = SleepColors.OnAmber
                )
            ) {
                Icon(
                    imageVector = Icons.Rounded.PlayArrow,
                    contentDescription = null,
                    modifier = Modifier.size(20.dp)
                )
                Spacer(modifier = Modifier.width(6.dp))
                Text(
                    text = "立即測試霸屏",
                    style = MaterialTheme.typography.labelLarge.copy(
                        fontSize = 15.sp,
                        fontWeight = FontWeight.Bold
                    )
                )
            }
        }
    }
}

/**
 * 對話框 1：缺漏必要權限引導（逐項列出缺漏權限與一鍵「前往設定」）。
 */
@Composable
fun MissingPermissionsDialog(
    missingPermissions: List<PermissionItemStatus>,
    onOpenPermission: (PermissionId) -> Unit,
    onDismiss: () -> Unit
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = SleepColors.CardSurface,
        titleContentColor = SleepColors.TextPrimary,
        textContentColor = SleepColors.TextSecondary,
        icon = {
            Icon(
                imageVector = Icons.Rounded.Warning,
                contentDescription = null,
                tint = SleepColors.Amber
            )
        },
        title = {
            Text(
                text = "尚缺必要系統權限",
                style = MaterialTheme.typography.titleLarge
            )
        },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text(
                    text = "啟動霸屏測試前，請先開啟以下必要權限，以確保全螢幕覆蓋與防切出正常運作：",
                    style = MaterialTheme.typography.bodyMedium,
                    color = SleepColors.TextSecondary
                )
                missingPermissions.forEach { item ->
                    Surface(
                        shape = RoundedCornerShape(12.dp),
                        color = SleepColors.InputSurface,
                        border = BorderStroke(1.dp, SleepColors.CardBorder)
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp)
                        ) {
                            Text(
                                text = item.title,
                                style = MaterialTheme.typography.titleMedium,
                                color = SleepColors.TextPrimary
                            )
                            Spacer(modifier = Modifier.height(4.dp))
                            Text(
                                text = item.description,
                                style = MaterialTheme.typography.bodySmall,
                                color = SleepColors.TextSecondary
                            )
                            Spacer(modifier = Modifier.height(8.dp))
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.End
                            ) {
                                OutlinedButton(
                                    onClick = { onOpenPermission(item.id) },
                                    shape = RoundedCornerShape(8.dp),
                                    border = BorderStroke(1.dp, SleepColors.Indigo),
                                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp)
                                ) {
                                    Text(
                                        text = "前往設定",
                                        style = MaterialTheme.typography.labelMedium,
                                        color = SleepColors.Indigo
                                    )
                                }
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text("稍後再說", color = SleepColors.TextSecondary)
            }
        }
    )
}

/**
 * 對話框 2：開始測試前安全確認。
 */
@Composable
fun TestConfirmDialog(
    selectedSeconds: Int,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = SleepColors.CardSurface,
        titleContentColor = SleepColors.TextPrimary,
        textContentColor = SleepColors.TextSecondary,
        title = {
            Text(
                text = "確定開始 $selectedSeconds 秒霸屏測試？",
                style = MaterialTheme.typography.titleLarge
            )
        },
        text = {
            Text(
                text = "測試期間將進入全螢幕黑屏並攔截切換其他 App，倒數歸零後自動歸還手機控制權（若已開啟鎖屏自動靜音，測試期間將暫時靜音媒體並於結束後自動恢復原音量；來電、緊急撥號與系統鬧鐘完全不受影響）。",
                style = MaterialTheme.typography.bodyMedium,
                color = SleepColors.TextSecondary
            )
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("取消", color = SleepColors.TextSecondary)
            }
        },
        confirmButton = {
            Button(
                onClick = onConfirm,
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.Amber,
                    contentColor = SleepColors.OnAmber
                )
            ) {
                Text(
                    text = "開始測試",
                    fontWeight = FontWeight.Bold
                )
            }
        }
    )
}

/**
 * 對話框 3：測試結束確認提示（歸還控制權）。
 */
@Composable
fun TestCompletedDialog(
    onDismiss: () -> Unit
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = SleepColors.CardSurface,
        titleContentColor = SleepColors.TextPrimary,
        textContentColor = SleepColors.TextSecondary,
        icon = {
            Icon(
                imageVector = Icons.Rounded.CheckCircle,
                contentDescription = null,
                tint = SleepColors.Emerald
            )
        },
        title = {
            Text(
                text = "測試完成",
                style = MaterialTheme.typography.titleLarge
            )
        },
        text = {
            Text(
                text = "霸屏測試已結束！手機操作控制權已完整歸還（若已開啟自動靜音，媒體音量已自動恢復為原本設定；來電與鬧鐘完全不受影響），請確認返回、切換與觸控皆恢復正常。",
                style = MaterialTheme.typography.bodyMedium,
                color = SleepColors.TextSecondary
            )
        },
        confirmButton = {
            Button(
                onClick = onDismiss,
                colors = ButtonDefaults.buttonColors(
                    containerColor = SleepColors.Emerald,
                    contentColor = SleepColors.Background
                )
            ) {
                Text(
                    text = "我知道了",
                    fontWeight = FontWeight.Bold
                )
            }
        }
    )
}

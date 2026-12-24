package com.sleepenforcer.android.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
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
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.KeyboardArrowUp
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.platform.PermissionItemStatus
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.ui.theme.SleepColors

/**
 * 系統權限檢核中心卡：
 * - 顯示必要權限就緒進度（2/2 已就緒 或 尚缺 X 項必要權限）。
 * - 首項提供側載解鎖前置步驟「允許受限設定」引導，並於正後方緊接「無障礙守護服務（協助工具）」等 5 項系統權限狀態與一鍵跳轉。
 * - 提供可展開的「各品牌省電與開機自啟提示」區塊。
 */
@Composable
fun PermissionCenterCard(
    permissionSnapshot: PermissionSnapshot,
    onRequestPermission: (PermissionId) -> Unit,
    modifier: Modifier = Modifier,
    embedded: Boolean = false
) {
    var brandTipsExpanded by rememberSaveable { mutableStateOf(false) }

    val missingRequiredCount = permissionSnapshot.missingRequiredItems().size
    val allRequiredReady = permissionSnapshot.hasAllRequiredPermissions
    val progressBadgeText = if (allRequiredReady) {
        "必要權限 ${permissionSnapshot.requiredReadyCount}/${permissionSnapshot.requiredTotalCount} 已就緒"
    } else {
        "尚缺 $missingRequiredCount 項必要權限"
    }
    val progressBadgeColor = if (allRequiredReady) SleepColors.Emerald else SleepColors.Amber
    val progressBadgeBg = if (allRequiredReady) SleepColors.EmeraldContainer else SleepColors.AmberContainer

    val bodyContent: @Composable () -> Unit = {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .then(if (embedded) Modifier else Modifier.padding(18.dp))
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "權限檢核中心",
                    style = MaterialTheme.typography.titleLarge,
                    color = SleepColors.TextPrimary,
                    modifier = Modifier.weight(1f, fill = false)
                )
                Spacer(modifier = Modifier.width(8.dp))
                SemanticPill(
                    text = progressBadgeText,
                    bgColor = progressBadgeBg,
                    borderColor = if (allRequiredReady) SleepColors.PillActiveBorder else SleepColors.PillWarnBorder,
                    textColor = progressBadgeColor,
                    showDot = true
                )
            }

            Spacer(modifier = Modifier.height(6.dp))
            Text(
                text = "從系統設定頁返回後會自動刷新狀態 · 核心守護離線運作，更新與同步僅限核准邊界",
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )

            Spacer(modifier = Modifier.height(14.dp))

            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                permissionSnapshot.items.forEach { item ->
                    PermissionStatusRow(
                        item = item,
                        onActionClick = { onRequestPermission(item.id) }
                    )
                }
            }

            Spacer(modifier = Modifier.height(14.dp))
            HorizontalDivider(color = SleepColors.Divider)
            Spacer(modifier = Modifier.height(8.dp))

            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable { brandTipsExpanded = !brandTipsExpanded }
                    .padding(vertical = 8.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    modifier = Modifier.weight(1f)
                ) {
                    Icon(
                        imageVector = Icons.Rounded.Info,
                        contentDescription = null,
                        tint = SleepColors.Indigo,
                        modifier = Modifier.size(18.dp)
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = "各品牌省電與開機自啟提示",
                        style = MaterialTheme.typography.titleMedium,
                        color = SleepColors.TextPrimary
                    )
                }
                Icon(
                    imageVector = if (brandTipsExpanded) {
                        Icons.Rounded.KeyboardArrowUp
                    } else {
                        Icons.Rounded.KeyboardArrowDown
                    },
                    contentDescription = if (brandTipsExpanded) "收合提示" else "展開提示",
                    tint = SleepColors.TextSecondary
                )
            }

            AnimatedVisibility(visible = brandTipsExpanded) {
                Surface(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 6.dp),
                    shape = RoundedCornerShape(14.dp),
                    color = SleepColors.InputSurface,
                    border = BorderStroke(1.dp, SleepColors.CardBorder)
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp)
                    ) {
                        BrandTipItem(
                            brand = "小米 / Redmi（HyperOS / MIUI）",
                            tip = "於「應用程式資訊」開啟自啟動、省電策略改為「無限制」，並在多工卡片上鎖定本 App。"
                        )
                        BrandTipItem(
                            brand = "三星（One UI）",
                            tip = "前往「電池 → 背景使用限制」，將本 App 加入「永不休眠的應用程式」。"
                        )
                        BrandTipItem(
                            brand = "OPPO / Realme / OnePlus（ColorOS）",
                            tip = "於「耗電管理」開啟「允許自啟動」與「允許背景活動」，並關閉深度省電最佳化。"
                        )
                        BrandTipItem(
                            brand = "vivo / iQOO（OriginOS）",
                            tip = "於「電池 → 背景耗電管理」設為「允許背景高耗電」，並在權限管理開啟自啟動。"
                        )
                        BrandTipItem(
                            brand = "華為 / 榮耀（EMUI / MagicOS）",
                            tip = "前往「應用程式啟動管理」改為「手動管理」，並開啟自動啟動、關聯啟動與背景活動。"
                        )
                    }
                }
            }
        }
    }

    if (embedded) {
        Column(modifier = modifier.fillMaxWidth()) {
            bodyContent()
        }
    } else {
        Card(
            modifier = modifier.fillMaxWidth(),
            shape = RoundedCornerShape(16.dp),
            colors = CardDefaults.cardColors(containerColor = SleepColors.CardSurface),
            border = BorderStroke(1.dp, SleepColors.CardBorder)
        ) {
            bodyContent()
        }
    }
}

@Composable
private fun PermissionStatusRow(
    item: PermissionItemStatus,
    onActionClick: () -> Unit
) {
    val isPreStep = item.id == PermissionId.RESTRICTED_SETTINGS
    val statusColor = when {
        item.isGranted -> SleepColors.Emerald
        item.isRequired -> SleepColors.CoralRed
        else -> SleepColors.Amber
    }
    val statusBg = when {
        item.isGranted -> SleepColors.EmeraldContainer
        item.isRequired -> SleepColors.CoralRedContainer
        else -> SleepColors.AmberContainer
    }
    val categoryLabel = when {
        isPreStep -> "前置步驟"
        item.isRequired -> "必要"
        else -> "建議"
    }
    val categoryBg = when {
        item.isRequired -> SleepColors.IndigoContainer
        isPreStep && !item.isGranted -> SleepColors.AmberContainer
        else -> SleepColors.CardSurface
    }
    val categoryColor = when {
        item.isRequired -> SleepColors.Indigo
        isPreStep && !item.isGranted -> SleepColors.Amber
        else -> SleepColors.TextSecondary
    }
    val statusLabel = when {
        isPreStep && item.isGranted -> "已就緒"
        isPreStep -> "待處理引導"
        item.isGranted -> "已啟用"
        else -> "未啟用"
    }
    val actionLabel = if (isPreStep) "前往應用程式資訊" else "前往啟用"

    Surface(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(14.dp),
        color = SleepColors.InputSurface,
        border = BorderStroke(
            width = 1.dp,
            color = if (!item.isGranted && item.isRequired) {
                SleepColors.CoralRed.copy(alpha = 0.35f)
            } else {
                SleepColors.CardBorder
            }
        )
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp)
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    modifier = Modifier.weight(1f)
                ) {
                    Text(
                        text = item.title,
                        style = MaterialTheme.typography.titleMedium,
                        color = SleepColors.TextPrimary,
                        modifier = Modifier.weight(1f, fill = false)
                    )
                    Spacer(modifier = Modifier.width(6.dp))
                    Surface(
                        shape = RoundedCornerShape(6.dp),
                        color = categoryBg
                    ) {
                        Text(
                            text = categoryLabel,
                            style = MaterialTheme.typography.labelMedium,
                            color = categoryColor,
                            maxLines = 1,
                            softWrap = false,
                            modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp)
                        )
                    }
                }

                Spacer(modifier = Modifier.width(8.dp))

                Surface(
                    shape = RoundedCornerShape(999.dp),
                    color = statusBg
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
                    ) {
                        if (item.isGranted) {
                            Icon(
                                imageVector = Icons.Rounded.CheckCircle,
                                contentDescription = null,
                                tint = statusColor,
                                modifier = Modifier.size(14.dp)
                            )
                            Spacer(modifier = Modifier.width(4.dp))
                        }
                        Text(
                            text = statusLabel,
                            style = MaterialTheme.typography.labelMedium,
                            color = statusColor,
                            maxLines = 1,
                            softWrap = false
                        )
                    }
                }
            }

            Spacer(modifier = Modifier.height(6.dp))

            Text(
                text = item.description,
                style = MaterialTheme.typography.bodySmall,
                color = SleepColors.TextSecondary
            )

            if (!item.isGranted) {
                Spacer(modifier = Modifier.height(10.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End
                ) {
                    OutlinedButton(
                        onClick = onActionClick,
                        shape = RoundedCornerShape(10.dp),
                        border = BorderStroke(
                            1.dp,
                            when {
                                item.isRequired -> SleepColors.Indigo
                                isPreStep -> SleepColors.Amber.copy(alpha = 0.55f)
                                else -> SleepColors.CardBorder
                            }
                        ),
                        colors = ButtonDefaults.outlinedButtonColors(
                            containerColor = when {
                                item.isRequired -> SleepColors.IndigoContainer
                                isPreStep -> SleepColors.AmberContainer
                                else -> SleepColors.CardSurface
                            },
                            contentColor = SleepColors.TextPrimary
                        ),
                        contentPadding = PaddingValues(horizontal = 14.dp, vertical = 8.dp)
                    ) {
                        Text(
                            text = actionLabel,
                            style = MaterialTheme.typography.labelLarge
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun BrandTipItem(
    brand: String,
    tip: String
) {
    Column {
        Text(
            text = brand,
            style = MaterialTheme.typography.labelLarge.copy(fontWeight = FontWeight.SemiBold),
            color = SleepColors.TextPrimary
        )
        Spacer(modifier = Modifier.height(2.dp))
        Text(
            text = tip,
            style = MaterialTheme.typography.bodySmall,
            color = SleepColors.TextSecondary
        )
    }
}

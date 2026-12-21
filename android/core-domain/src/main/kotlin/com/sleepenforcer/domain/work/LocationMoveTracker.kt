package com.sleepenforcer.domain.work

import kotlin.math.asin
import kotlin.math.cos
import kotlin.math.sin
import kotlin.math.sqrt

/**
 * 選配低耗電定位明顯移動偵測器（純 Kotlin，零 Android 依賴）。
 *
 * 隱私與電量鐵則（design.md §7.2 B）：
 * - 僅於純記憶體暫存單一參考座標 `(lat, lon)`，絕不建立軌跡陣列、不落盤、不 log、不上傳。
 * - 判定 Haversine 位移 >= 50 公尺時觸發重置並立即以新座標覆蓋丟棄舊座標。
 * - 關屏／停用／夜間鎖定時呼叫 [clear] 立即清空記憶體座標。
 */
class LocationMoveTracker(
    private val cooldownMs: Long = DEFAULT_COOLDOWN_MS
) {
    companion object {
        const val EARTH_RADIUS_METERS = 6_371_000.0
        const val MIN_MOVE_METERS = WorkGuardSettings.MIN_LOCATION_MOVE_METERS
        const val DEFAULT_COOLDOWN_MS = 60_000L

        /**
         * 使用 Haversine 公式計算兩組 WGS84 座標間球面距離（公尺）。
         */
        fun haversineMeters(
            lat1: Double,
            lon1: Double,
            lat2: Double,
            lon2: Double
        ): Double {
            val dLat = Math.toRadians(lat2 - lat1)
            val dLon = Math.toRadians(lon2 - lon1)
            val radLat1 = Math.toRadians(lat1)
            val radLat2 = Math.toRadians(lat2)

            val sinLat = sin(dLat / 2.0)
            val sinLon = sin(dLon / 2.0)
            val a = (sinLat * sinLat + cos(radLat1) * cos(radLat2) * sinLon * sinLon).coerceIn(0.0, 1.0)
            val c = 2.0 * asin(sqrt(a))
            return EARTH_RADIUS_METERS * c
        }
    }

    private var anchorLat: Double = Double.NaN
    private var anchorLon: Double = Double.NaN
    private var lastTimestampMs: Long = Long.MIN_VALUE
    private var lastTriggerMs: Long = Long.MIN_VALUE

    val hasAnchor: Boolean
        get() = anchorLat.isFinite() && anchorLon.isFinite()

    /**
     * 評估一筆約略定位座標；距離參考座標 >= 50 公尺（且非冷卻中）時回傳 true，
     * 並立即以新座標覆蓋丟棄舊座標。
     */
    fun onLocationUpdate(
        latitude: Double,
        longitude: Double,
        timestampMs: Long,
        minDistanceMeters: Double = MIN_MOVE_METERS
    ): Boolean {
        if (!isValidCoordinate(latitude, longitude)) {
            return false
        }
        if (lastTimestampMs != Long.MIN_VALUE && timestampMs < lastTimestampMs) {
            return false
        }

        val effectiveThreshold = if (minDistanceMeters.isFinite()) {
            minDistanceMeters.coerceAtLeast(MIN_MOVE_METERS)
        } else {
            MIN_MOVE_METERS
        }

        lastTimestampMs = timestampMs

        if (!hasAnchor) {
            anchorLat = latitude
            anchorLon = longitude
            return false
        }

        val distance = haversineMeters(anchorLat, anchorLon, latitude, longitude)
        if (distance >= effectiveThreshold) {
            // 立即以新座標覆蓋丟棄舊座標，絕不保留歷史軌跡
            anchorLat = latitude
            anchorLon = longitude

            val inCooldown = lastTriggerMs != Long.MIN_VALUE && (timestampMs - lastTriggerMs) < cooldownMs
            if (inCooldown) {
                return false
            }
            lastTriggerMs = timestampMs
            return true
        }

        return false
    }

    /**
     * 立即清除記憶體中暫存之參考座標與冷卻時間。
     */
    fun clear() {
        anchorLat = Double.NaN
        anchorLon = Double.NaN
        lastTimestampMs = Long.MIN_VALUE
        lastTriggerMs = Long.MIN_VALUE
    }

    override fun toString(): String {
        // 避免意外將座標寫入任何除錯字串或日誌
        return "LocationMoveTracker(hasAnchor=$hasAnchor)"
    }

    private fun isValidCoordinate(lat: Double, lon: Double): Boolean {
        return lat.isFinite() && lon.isFinite() && lat in -90.0..90.0 && lon in -180.0..180.0
    }
}

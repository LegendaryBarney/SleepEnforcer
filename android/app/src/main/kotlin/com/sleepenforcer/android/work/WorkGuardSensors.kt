package com.sleepenforcer.android.work

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.os.Looper
import androidx.core.content.ContextCompat
import com.sleepenforcer.domain.sync.ActivityResetReason
import com.sleepenforcer.domain.work.LocationMoveTracker
import com.sleepenforcer.domain.work.StepMotionTracker
import com.sleepenforcer.domain.work.WorkGuardSettings

data class WorkSensorStatus(
    val stepSensorAvailable: Boolean = false,
    val stepPermissionGranted: Boolean = false,
    val stepTrackingActive: Boolean = false,
    val locationPermissionGranted: Boolean = false,
    val locationTrackingActive: Boolean = false
)

interface StepSensorBackend {
    fun isHardwareAvailable(): Boolean
    fun start(onCumulativeSteps: (Long) -> Unit): Boolean
    fun stop()
}

interface CoarseLocationBackend {
    fun start(onCoarseLocation: (latitude: Double, longitude: Double) -> Unit): Boolean
    fun stop()
}

/**
 * 原生硬體計步感測器後端（`TYPE_STEP_COUNTER` + 5 秒硬體批次上報省電模式）。
 */
class AndroidStepSensorBackend(context: Context) : StepSensorBackend {
    private val appContext: Context = context.applicationContext
    private var sensorManager: SensorManager? = null
    private var activeListener: SensorEventListener? = null

    override fun isHardwareAvailable(): Boolean {
        val manager = runCatching {
            appContext.getSystemService(SensorManager::class.java)
        }.getOrNull() ?: return false
        return manager.getDefaultSensor(Sensor.TYPE_STEP_COUNTER) != null
    }

    override fun start(onCumulativeSteps: (Long) -> Unit): Boolean {
        stop()
        val manager = runCatching {
            appContext.getSystemService(SensorManager::class.java)
        }.getOrNull() ?: return false
        val stepSensor = manager.getDefaultSensor(Sensor.TYPE_STEP_COUNTER) ?: return false

        val listener = object : SensorEventListener {
            override fun onSensorChanged(event: SensorEvent?) {
                val raw = event?.values?.firstOrNull() ?: return
                if (!raw.isFinite() || raw < 0f) return
                onCumulativeSteps(raw.toLong())
            }

            override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit
        }

        val registered = try {
            manager.registerListener(
                listener,
                stepSensor,
                SensorManager.SENSOR_DELAY_NORMAL,
                STEP_MAX_REPORT_LATENCY_US
            )
        } catch (_: SecurityException) {
            false
        } catch (_: Exception) {
            false
        }

        return if (registered) {
            sensorManager = manager
            activeListener = listener
            true
        } else {
            false
        }
    }

    override fun stop() {
        val listener = activeListener ?: return
        activeListener = null
        val manager = sensorManager
        sensorManager = null
        if (manager != null) {
            runCatching { manager.unregisterListener(listener) }
        }
    }

    companion object {
        // 5 秒硬體批次上報，符合 design.md §7.2 / §9 低耗電要求
        const val STEP_MAX_REPORT_LATENCY_US = 5_000_000
    }
}

/**
 * 選配低耗電約略定位後端（僅限 `NETWORK_PROVIDER`，嚴禁 `GPS_PROVIDER`）。
 * 注意：未呼叫 [start] 前絕不存取 `LocationManager` 系統服務。
 */
class AndroidCoarseLocationBackend(context: Context) : CoarseLocationBackend {
    private val appContext: Context = context.applicationContext
    private var locationManager: LocationManager? = null
    private var activeListener: LocationListener? = null

    @SuppressLint("MissingPermission")
    override fun start(onCoarseLocation: (latitude: Double, longitude: Double) -> Unit): Boolean {
        stop()
        val hasCoarse = ContextCompat.checkSelfPermission(
            appContext,
            Manifest.permission.ACCESS_COARSE_LOCATION
        ) == PackageManager.PERMISSION_GRANTED
        if (!hasCoarse) {
            return false
        }

        val manager = runCatching {
            appContext.getSystemService(LocationManager::class.java)
        }.getOrNull() ?: return false

        val networkEnabled = runCatching {
            manager.isProviderEnabled(LocationManager.NETWORK_PROVIDER)
        }.getOrDefault(false)
        if (!networkEnabled) {
            return false
        }

        val listener = LocationListener { location: Location ->
            // 僅傳入純記憶體距離計算，絕不寫檔、不 log、不上傳座標
            onCoarseLocation(location.latitude, location.longitude)
        }

        val registered = try {
            manager.requestLocationUpdates(
                LocationManager.NETWORK_PROVIDER,
                MIN_LOCATION_INTERVAL_MS,
                MIN_LOCATION_DISTANCE_METERS,
                listener,
                Looper.getMainLooper()
            )
            true
        } catch (_: SecurityException) {
            false
        } catch (_: IllegalArgumentException) {
            false
        } catch (_: Exception) {
            false
        }

        return if (registered) {
            locationManager = manager
            activeListener = listener
            true
        } else {
            false
        }
    }

    override fun stop() {
        val listener = activeListener ?: return
        activeListener = null
        val manager = locationManager
        locationManager = null
        if (manager != null) {
            runCatching { manager.removeUpdates(listener) }
        }
    }

    companion object {
        const val MIN_LOCATION_INTERVAL_MS = 120_000L
        const val MIN_LOCATION_DISTANCE_METERS = 25f
    }
}

/**
 * 整合低耗電硬體計步（主偵測）與選配約略定位移動（預設關閉）之感測器管理器。
 * - `locationMoveEnabled == false` 時絕不觸碰 `LocationManager`。
 * - 關屏／停用／夜間鎖定時立刻呼叫 [stopAll] 取消監聽並清空記憶體座標。
 */
class WorkGuardSensors(
    private val stepBackend: StepSensorBackend,
    private val locationBackend: CoarseLocationBackend,
    private val activityPermissionProvider: () -> Boolean,
    private val coarseLocationPermissionProvider: () -> Boolean,
    private val nowMsProvider: () -> Long = { System.currentTimeMillis() },
    private val stepTracker: StepMotionTracker = StepMotionTracker(),
    private val locationTracker: LocationMoveTracker = LocationMoveTracker(),
    private val onActiveMoveDetected: (ActivityResetReason) -> Unit
) {
    @Volatile
    private var stepActive: Boolean = false

    @Volatile
    private var locationActive: Boolean = false

    fun currentStatus(): WorkSensorStatus {
        return WorkSensorStatus(
            stepSensorAvailable = runCatching { stepBackend.isHardwareAvailable() }.getOrDefault(false),
            stepPermissionGranted = runCatching { activityPermissionProvider() }.getOrDefault(false),
            stepTrackingActive = stepActive,
            locationPermissionGranted = runCatching { coarseLocationPermissionProvider() }.getOrDefault(false),
            locationTrackingActive = locationActive
        )
    }

    fun syncWithState(settings: WorkGuardSettings, shouldMonitor: Boolean): WorkSensorStatus {
        if (!shouldMonitor) {
            stopAll()
            return currentStatus()
        }

        // 1. 低耗電硬體計步（預設開啟、選配授權，拒權／無硬體安全降級不崩潰）
        val stepGranted = runCatching { activityPermissionProvider() }.getOrDefault(false)
        val wantSteps = settings.stepDetectionEnabled && stepGranted && stepBackend.isHardwareAvailable()
        if (wantSteps && !stepActive) {
            val threshold = settings.stepThreshold
            stepActive = runCatching {
                stepBackend.start { cumulativeSteps ->
                    val triggered = stepTracker.onReading(
                        cumulativeSteps = cumulativeSteps,
                        timestampMs = nowMsProvider(),
                        threshold = threshold
                    )
                    if (triggered) {
                        onActiveMoveDetected(ActivityResetReason.Steps)
                    }
                }
            }.getOrDefault(false)
        } else if (!wantSteps && stepActive) {
            stepBackend.stop()
            stepTracker.reset()
            stepActive = false
        }

        // 2. 選配約略定位移動（預設關閉；關閉時絕不呼叫 locationBackend.start）
        if (!settings.locationMoveEnabled) {
            if (locationActive) {
                locationBackend.stop()
                locationActive = false
            }
            locationTracker.clear()
        } else {
            val locGranted = runCatching { coarseLocationPermissionProvider() }.getOrDefault(false)
            if (locGranted && !locationActive) {
                locationActive = runCatching {
                    locationBackend.start { lat, lon ->
                        val moved = locationTracker.onLocationUpdate(
                            latitude = lat,
                            longitude = lon,
                            timestampMs = nowMsProvider(),
                            minDistanceMeters = WorkGuardSettings.MIN_LOCATION_MOVE_METERS
                        )
                        if (moved) {
                            onActiveMoveDetected(ActivityResetReason.Location)
                        }
                    }
                }.getOrDefault(false)
            } else if (!locGranted && locationActive) {
                locationBackend.stop()
                locationTracker.clear()
                locationActive = false
            }
        }

        return currentStatus()
    }

    fun stopAll(): WorkSensorStatus {
        if (stepActive) {
            runCatching { stepBackend.stop() }
            stepActive = false
        }
        stepTracker.reset()

        if (locationActive) {
            runCatching { locationBackend.stop() }
            locationActive = false
        }
        locationTracker.clear()
        return currentStatus()
    }
}

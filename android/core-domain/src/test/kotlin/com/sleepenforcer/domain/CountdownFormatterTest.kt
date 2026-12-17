package com.sleepenforcer.domain

import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.Duration

class CountdownFormatterTest {

    @Test
    fun formatHmsFloorsZeroAndNegative() {
        assertEquals("00:00:00", CountdownFormatter.formatHms(Duration.ZERO))
        assertEquals("00:00:00", CountdownFormatter.formatHms(Duration.ofSeconds(-5)))
        assertEquals("00:00:00", CountdownFormatter.formatHms(Duration.ofMillis(-1)))
    }

    @Test
    fun formatHmsCeilsSubSecondRemainders() {
        assertEquals("00:00:01", CountdownFormatter.formatHms(Duration.ofMillis(1)))
        assertEquals("00:00:01", CountdownFormatter.formatHms(Duration.ofMillis(200)))
        assertEquals("00:00:01", CountdownFormatter.formatHms(Duration.ofMillis(999)))
        assertEquals("00:00:01", CountdownFormatter.formatHms(Duration.ofSeconds(1)))
        assertEquals("00:00:02", CountdownFormatter.formatHms(Duration.ofMillis(1001)))
    }

    @Test
    fun formatHmsFormatsMinutesAndHoursCorrectly() {
        assertEquals("00:00:10", CountdownFormatter.formatHms(Duration.ofSeconds(10)))
        assertEquals("00:59:59", CountdownFormatter.formatHms(Duration.ofSeconds(3599)))
        assertEquals("01:00:00", CountdownFormatter.formatHms(Duration.ofSeconds(3600)))
        assertEquals("01:30:00", CountdownFormatter.formatHms(Duration.ofMinutes(90)))
        assertEquals("08:00:00", CountdownFormatter.formatHms(Duration.ofMinutes(480)))
    }

    @Test
    fun formatUntilNextCoversUnderOneMinuteMinutesAndHours() {
        assertEquals("不到 1 分鐘", CountdownFormatter.formatUntilNext(Duration.ofSeconds(-10)))
        assertEquals("不到 1 分鐘", CountdownFormatter.formatUntilNext(Duration.ZERO))
        assertEquals("不到 1 分鐘", CountdownFormatter.formatUntilNext(Duration.ofSeconds(59)))
        assertEquals("1 分鐘", CountdownFormatter.formatUntilNext(Duration.ofMinutes(1)))
        assertEquals("59 分鐘", CountdownFormatter.formatUntilNext(Duration.ofMinutes(59)))
        assertEquals("1 小時 0 分", CountdownFormatter.formatUntilNext(Duration.ofMinutes(60)))
        assertEquals("2 小時 15 分", CountdownFormatter.formatUntilNext(Duration.ofMinutes(135)))
    }
}

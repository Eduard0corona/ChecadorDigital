package com.jornada.devicekeys

import android.content.Context
import android.os.SystemClock
import android.provider.Settings

/**
 * Monotonic clock and boot identifier for offline punches (05 sections 6.1 and 6.5, ADR-005).
 *
 * `monotonicNs` MUST include the time the device spends in deep sleep, or the offline estimate
 * `lastSync.serverInstant + (monotonicNs - lastSync.monotonicNs)` drifts every time the phone idles. Android's
 * `SystemClock.elapsedRealtimeNanos()` does ("nanoseconds since boot, including time spent in sleep").
 * Forbidden here: `System.nanoTime()` and `SystemClock.uptimeMillis()` (both stop in deep sleep) and
 * `SystemClock.currentThreadTimeMillis()`.
 */
internal object DeviceClock {
  /** Decimal nanoseconds since boot, including deep sleep. A string: it exceeds 2^53 after about 104 days of uptime. */
  fun monotonicNs(): String = SystemClock.elapsedRealtimeNanos().toString()

  /**
   * `Settings.Global.BOOT_COUNT` as a decimal string: stable until the next reboot, and different after it. Together
   * with "the monotonic counter went backwards" it is how the server detects a reboot (05 section 6.1).
   * Every failure to read it is `E_UNSUPPORTED` ("this device cannot give a boot id"), on both platforms: the app
   * handles any clock failure as "no usable anchor" (RN-007), so there is no separate code for a failed reading. The
   * setting is documented from API 24; a device that hides it, or an OEM that denies access, ends here.
   */
  fun bootId(context: Context): String =
    try {
      Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT).toString()
    } catch (ignored: Settings.SettingNotFoundException) {
      throw failure(ErrorCodes.UNSUPPORTED, "This device does not expose Settings.Global.BOOT_COUNT")
    } catch (error: SecurityException) {
      throw failure(ErrorCodes.UNSUPPORTED, "Could not read the boot count: ${describeFailure(error)}")
    }

  /**
   * The three readings as close together as possible: the boot id first (it can take a binder round trip to the
   * settings provider, so it must not sit between the two clocks), then the monotonic clock and the wall clock
   * back to back. `wallClockEpochMs` is a JavaScript number (a double holds every millisecond until the year 285,616).
   */
  fun snapshot(context: Context): Map<String, Any> {
    val bootId = bootId(context)
    val monotonicNs = SystemClock.elapsedRealtimeNanos()
    val wallClockEpochMs = System.currentTimeMillis()
    return mapOf(
      "monotonicNs" to monotonicNs.toString(),
      "bootId" to bootId,
      "wallClockEpochMs" to wallClockEpochMs.toDouble(),
    )
  }
}

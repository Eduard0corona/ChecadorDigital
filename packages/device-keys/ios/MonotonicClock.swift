// Monotonic clock, boot identifier and wall clock (05 section 6.1, 05 section 6.5, D50).
//
// - `monotonicNs` is `clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)`, the equivalent of `mach_continuous_time()`: it keeps
//   counting while the device sleeps, unlike `ProcessInfo.systemUptime` and `CLOCK_UPTIME_RAW`
//   (`mach_absolute_time()`), which stop. NEVER use `systemUptime` here: it would break the offline time estimation.
//   It restarts from a small value at every reboot.
// - `bootId` is derived from `sysctl kern.boottime`. That value is "now minus uptime" computed with the WALL clock, so
//   it changes with a reboot but also when the wall clock is stepped (the user changes the time, a large network time
//   correction). It is only useful as a change detector TOGETHER WITH the regression rule "current monotonic < last
//   stored monotonic implies a reboot" (05 section 6.1). It is not an identifier of the device and not a secret.
// - `wallClockEpochMs` is the wall clock (`CLOCK_REALTIME`), kept only as the "claimed" time (D50). It is not trusted.
//
// The values are plain numbers; nothing here is personal data and nothing is logged.

import Foundation

enum MonotonicClock {
  struct Snapshot {
    let monotonicNs: UInt64
    let bootId: String
    let wallClockEpochMs: Int
  }

  /// Nanoseconds of the continuous monotonic clock (includes deep sleep). Never 0.
  static func monotonicNs() throws -> UInt64 {
    let value = clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)
    guard value != 0 else {
      throw DeviceKeysFailure(.unsupported, "The monotonic clock could not be read")
    }
    return value
  }

  /// The boot time in whole seconds since the epoch, as a decimal string: stable until the next reboot (or a wall clock step).
  static func bootId() throws -> String {
    var boot = timeval()
    var size = MemoryLayout<timeval>.stride
    guard sysctlbyname("kern.boottime", &boot, &size, nil, 0) == 0, boot.tv_sec > 0 else {
      throw DeviceKeysFailure(.unsupported, "The boot time could not be read")
    }
    return String(boot.tv_sec)
  }

  /// Boot id, monotonic clock and wall clock read back to back. The monotonic reading is bracketed by two wall clock
  /// readings and the wall clock reported is their midpoint, so the pair (monotonic, wall) describes the same instant
  /// to within microseconds.
  static func snapshot() throws -> Snapshot {
    let boot = try bootId()
    let wallBefore = clock_gettime_nsec_np(CLOCK_REALTIME)
    let monotonic = try monotonicNs()
    let wallAfter = clock_gettime_nsec_np(CLOCK_REALTIME)
    guard wallBefore != 0, wallAfter != 0 else {
      throw DeviceKeysFailure(.unsupported, "The wall clock could not be read")
    }
    // If the wall clock was stepped backwards between the two readings, the later one is the better estimate.
    let midpointNs = wallAfter >= wallBefore ? wallBefore + (wallAfter - wallBefore) / 2 : wallAfter
    let epochMs = midpointNs / 1_000_000
    guard epochMs <= UInt64(Int.max) else {
      throw DeviceKeysFailure(.unsupported, "The wall clock is out of range")
    }
    return Snapshot(monotonicNs: monotonic, bootId: boot, wallClockEpochMs: Int(epochMs))
  }
}

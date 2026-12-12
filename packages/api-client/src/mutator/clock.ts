/**
 * The clock of the server as this device sees it: how far ahead of the device it is, from the `Date` header of the last answer of the API
 * (RFC 9110 §6.6.1, whole seconds). The times the API sends, such as until when an authentication counts as recent (05 §8.3), are compared with it
 * and not with the clock of the device, which may be wrong by minutes. An answer without a usable `Date` leaves the clock of the device.
 */
let offsetMs = 0;

/** Takes the `Date` header of an answer of the API, received at `receivedAt` by the clock of the device. */
export function observeServerDate(date: string | null, receivedAt: number = Date.now()): void {
  const server = date === null ? Number.NaN : Date.parse(date);
  offsetMs = Number.isNaN(server) ? 0 : server - receivedAt;
}

/** Now by the clock of the server, as far as this device can tell (to a second or two: the header has whole seconds and the answer took a while). */
export function serverNow(): number {
  return Date.now() + offsetMs;
}

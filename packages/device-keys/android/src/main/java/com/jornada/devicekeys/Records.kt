package com.jornada.devicekeys

import expo.modules.kotlin.records.Field
import expo.modules.kotlin.records.Record

/**
 * Options of `requestIntegrityToken`. Missing or empty values are rejected with `E_INVALID_ARGUMENT`.
 *
 * The options of `generateKey` are NOT a `Record`: a `Record` ignores the properties it does not declare, and the
 * module must reject unknown options like the Swift module and `src/validation.ts` do. They arrive as a map and are
 * validated by [Arguments.generateKeyOptions].
 */
internal class IntegrityTokenOptions : Record {
  /**
   * Text of up to 500 bytes that binds the token to the request being protected. The TypeScript helper derives it from
   * `envelopeSha256`: base64url without padding of its 32 bytes (43 characters). Never sensitive data in the clear.
   */
  @Field
  val requestHash: String = ""

  /** Google Cloud project number, decimal digits. */
  @Field
  val cloudProjectNumber: String = ""
}

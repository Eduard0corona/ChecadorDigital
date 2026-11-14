package com.jornada.devicekeys

import android.content.Context
import com.google.android.gms.tasks.Task
import com.google.android.play.core.integrity.IntegrityManagerFactory
import com.google.android.play.core.integrity.StandardIntegrityException
import com.google.android.play.core.integrity.StandardIntegrityManager.PrepareIntegrityTokenRequest
import com.google.android.play.core.integrity.StandardIntegrityManager.StandardIntegrityTokenProvider
import com.google.android.play.core.integrity.StandardIntegrityManager.StandardIntegrityTokenRequest
import com.google.android.play.core.integrity.model.StandardIntegrityErrorCode
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Play Integrity API, STANDARD request (`StandardIntegrityManager`): prepare the token provider once ("warm up"),
 * then request a token bound to a `requestHash` whenever a sensitive call needs one (SEC-015, 05 section 6.1).
 *
 * What is cached is the token PROVIDER (the official flow: "your app holds the integrity token provider in memory"),
 * never a token or a verdict: every call to [requestToken] produces a new token (SEC-015: verdicts are not cached).
 * Preparing is rate limited by Google (5 times per minute per app instance) and counts against the daily quota of the
 * Cloud project, so the provider is reused until Google says it expired.
 *
 * The token is decrypted and verified by the backend (`playintegrity.googleapis.com`), never in the app.
 */
internal class PlayIntegrityClient {
  private val mutex = Mutex()
  private var provider: StandardIntegrityTokenProvider? = null
  private var providerProject: Long = 0

  /**
   * @param requestHash text of at most 500 bytes that binds the token to the request (hash it: Google sees it in
   *   cleartext, and the docs say never to put sensitive data in it).
   * @param cloudProjectNumber the Google Cloud project number linked to the app in Play Console.
   * @throws DeviceKeysFailure `E_INTEGRITY_FAILED` for any failure of the API, with the Play error name and number.
   */
  suspend fun requestToken(context: Context, requestHash: String, cloudProjectNumber: Long): String {
    try {
      val first = providerFor(context, cloudProjectNumber, expired = null)
      return try {
        first.request(tokenRequest(requestHash)).awaitResult().token()
      } catch (error: StandardIntegrityException) {
        if (error.errorCode != StandardIntegrityErrorCode.INTEGRITY_TOKEN_PROVIDER_INVALID) throw error
        // The provider expired, or the user cleared the Play Store data: prepare a new one, once, and retry.
        providerFor(context, cloudProjectNumber, expired = first).request(tokenRequest(requestHash)).awaitResult().token()
      }
    } catch (error: CancellationException) {
      throw error
    } catch (error: DeviceKeysFailure) {
      throw error
    } catch (error: Exception) {
      throw failure(ErrorCodes.INTEGRITY_FAILED, "Play Integrity request failed: ${describeIntegrityFailure(error)}")
    }
  }

  /**
   * The cached provider, or a freshly prepared one. When [expired] is given, a cached provider that is a different
   * instance was already replaced by a concurrent call and is reused instead of preparing yet another one.
   */
  private suspend fun providerFor(context: Context, project: Long, expired: StandardIntegrityTokenProvider?): StandardIntegrityTokenProvider =
    mutex.withLock {
      val cached = provider
      if (cached != null && providerProject == project && cached !== expired) return@withLock cached
      val manager = IntegrityManagerFactory.createStandard(context.applicationContext)
      val prepared = manager
        .prepareIntegrityToken(PrepareIntegrityTokenRequest.builder().setCloudProjectNumber(project).build())
        .awaitResult()
      provider = prepared
      providerProject = project
      prepared
    }

  private fun tokenRequest(requestHash: String): StandardIntegrityTokenRequest =
    StandardIntegrityTokenRequest.builder().setRequestHash(requestHash).build()

  private fun describeIntegrityFailure(error: Throwable): String =
    if (error is StandardIntegrityException) {
      "${integrityErrorName(error.errorCode)} (code ${error.errorCode})"
    } else {
      describeFailure(error)
    }

  /** Names of `StandardIntegrityErrorCode` (library 1.6.0), so a failure can be read without a table at hand. */
  private fun integrityErrorName(code: Int): String = when (code) {
    StandardIntegrityErrorCode.API_NOT_AVAILABLE -> "API_NOT_AVAILABLE"
    StandardIntegrityErrorCode.PLAY_STORE_NOT_FOUND -> "PLAY_STORE_NOT_FOUND"
    StandardIntegrityErrorCode.NETWORK_ERROR -> "NETWORK_ERROR"
    StandardIntegrityErrorCode.APP_NOT_INSTALLED -> "APP_NOT_INSTALLED"
    StandardIntegrityErrorCode.PLAY_SERVICES_NOT_FOUND -> "PLAY_SERVICES_NOT_FOUND"
    StandardIntegrityErrorCode.APP_UID_MISMATCH -> "APP_UID_MISMATCH"
    StandardIntegrityErrorCode.TOO_MANY_REQUESTS -> "TOO_MANY_REQUESTS"
    StandardIntegrityErrorCode.CANNOT_BIND_TO_SERVICE -> "CANNOT_BIND_TO_SERVICE"
    StandardIntegrityErrorCode.GOOGLE_SERVER_UNAVAILABLE -> "GOOGLE_SERVER_UNAVAILABLE"
    StandardIntegrityErrorCode.PLAY_STORE_VERSION_OUTDATED -> "PLAY_STORE_VERSION_OUTDATED"
    StandardIntegrityErrorCode.PLAY_SERVICES_VERSION_OUTDATED -> "PLAY_SERVICES_VERSION_OUTDATED"
    StandardIntegrityErrorCode.CLOUD_PROJECT_NUMBER_IS_INVALID -> "CLOUD_PROJECT_NUMBER_IS_INVALID"
    StandardIntegrityErrorCode.REQUEST_HASH_TOO_LONG -> "REQUEST_HASH_TOO_LONG"
    StandardIntegrityErrorCode.CLIENT_TRANSIENT_ERROR -> "CLIENT_TRANSIENT_ERROR"
    StandardIntegrityErrorCode.INTEGRITY_TOKEN_PROVIDER_INVALID -> "INTEGRITY_TOKEN_PROVIDER_INVALID"
    StandardIntegrityErrorCode.INTERNAL_ERROR -> "INTERNAL_ERROR"
    else -> "UNKNOWN"
  }
}

/** `Task` (Google Play services) as a suspend function, without adding `kotlinx-coroutines-play-services`. */
private suspend fun <T> Task<T>.awaitResult(): T = suspendCancellableCoroutine { continuation ->
  addOnSuccessListener { result -> continuation.resume(result) }
  addOnFailureListener { error -> continuation.resumeWithException(error) }
  addOnCanceledListener { continuation.cancel() }
}

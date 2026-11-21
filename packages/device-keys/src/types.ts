/**
 * Types of the `JornadaDeviceKeys` native module and of the public API of `@jornada/device-keys`.
 *
 * Every binary value is base64url WITHOUT padding, except the Android attestation certificates, which are standard
 * base64 DER (the form `Certificate.getEncoded()` is usually shipped in). The shapes below are the contract between
 * the TypeScript layer and the Kotlin and Swift implementations (BLK-F0-002).
 */
import type { ClockSnapshot } from './clock';

/** base64url without padding (RFC 4648 §5). */
export type Base64Url = string;

/**
 * Where the private key lives. `Software` means there is NO secure hardware (the `WeakKeyStorage` path of 05 §6.1
 * and 08 RR-12: shorter offline window).
 */
export type KeyStorageLevel = 'StrongBox' | 'TEE' | 'SecureEnclave' | 'Software';

export const KEY_STORAGE_LEVELS: readonly KeyStorageLevel[] = [
  'StrongBox',
  'TEE',
  'SecureEnclave',
  'Software',
];

/** Public key as a JWK (RFC 7517/7518): exactly these four members, `x` and `y` are 32 bytes each. */
export interface EcP256PublicJwk {
  readonly kty: 'EC';
  readonly crv: 'P-256';
  readonly x: Base64Url;
  readonly y: Base64Url;
}

export interface GenerateKeyOptions {
  /** Server challenge for Android Key Attestation (1..128 bytes). Without it, `getKeyAttestation` fails. */
  readonly attestationChallenge?: Base64Url;
  /** Android: try StrongBox first and fall back to the TEE. Default `true`. */
  readonly preferStrongBox?: boolean;
  /** Reject with `E_NO_SECURE_HARDWARE` instead of creating a software key. Default `false`. */
  readonly requireHardware?: boolean;
}

export interface GenerateKeyResult {
  readonly publicKeyJwk: EcP256PublicJwk;
  readonly keyStorageLevel: KeyStorageLevel;
  /** False when the alias already existed and the existing key was returned (idempotent call). */
  readonly created: boolean;
}

export interface KeyAttestation {
  readonly format: 'android-key-attestation';
  /** X.509 certificates, DER in standard base64, leaf first. */
  readonly certificateChain: readonly string[];
}

export interface IntegrityTokenOptions {
  /**
   * Play Integrity `requestHash`: text of up to 500 bytes that binds the token to the request being protected. For a
   * punch it is `deriveAttestationBinding(envelopeSha256).requestHash` (43 characters).
   */
  readonly requestHash: string;
  /** Google Cloud project number (decimal digits). */
  readonly cloudProjectNumber: string;
}

export interface IntegrityTokenResult {
  readonly token: string;
}

export interface AppAttestKeyResult {
  readonly keyId: string;
}

export interface AppAttestAttestationResult {
  readonly attestationObject: Base64Url;
}

export interface AppAttestAssertionResult {
  readonly assertion: Base64Url;
}

/**
 * The raw module registered by Expo Modules under the name `JornadaDeviceKeys`. All functions are asynchronous.
 * Use the wrappers exported by this package instead: they validate arguments and results and map errors.
 */
export interface JornadaDeviceKeysNativeModule {
  generateKey(
    alias: string,
    options: {
      attestationChallenge?: Base64Url;
      preferStrongBox: boolean;
      requireHardware: boolean;
    },
  ): Promise<GenerateKeyResult>;
  hasKey(alias: string): Promise<boolean>;
  deleteKey(alias: string): Promise<void>;
  getPublicKeyJwk(alias: string): Promise<EcP256PublicJwk>;
  getKeyStorageLevel(alias: string): Promise<KeyStorageLevel>;
  /** ECDSA-P256-SHA256 over the bytes of `messageBase64Url`; the DER signature in base64url. Never P1363. */
  sign(alias: string, messageBase64Url: Base64Url): Promise<Base64Url>;
  /** EXPERIMENTAL: signs a 32-byte SHA-256 digest that was already computed. */
  signDigest(alias: string, digestBase64Url: Base64Url): Promise<Base64Url>;
  getKeyAttestation(alias: string): Promise<KeyAttestation>;
  requestIntegrityToken(options: IntegrityTokenOptions): Promise<IntegrityTokenResult>;
  appAttestIsSupported(): Promise<boolean>;
  appAttestGenerateKey(): Promise<AppAttestKeyResult>;
  appAttestAttestKey(
    keyId: string,
    clientDataHashBase64Url: Base64Url,
  ): Promise<AppAttestAttestationResult>;
  appAttestGenerateAssertion(
    keyId: string,
    clientDataHashBase64Url: Base64Url,
  ): Promise<AppAttestAssertionResult>;
  /** Decimal nanoseconds of the monotonic clock that includes deep sleep. */
  getMonotonicNs(): Promise<string>;
  getBootId(): Promise<string>;
  getClockSnapshot(): Promise<ClockSnapshot>;
}

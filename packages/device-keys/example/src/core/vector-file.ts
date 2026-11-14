import type { EcP256PublicJwk, KeyStorageLevel } from '@jornada/device-keys';

import { formatCompactUtcDate } from './time-format';

/** `format` of tests/vectors/envelope-v1/*.json (see the README.md of that folder). */
export const VECTOR_FILE_FORMAT = 'jornada-envelope-signature-vectors/v1';

/** Minimum number of valid signatures per physical device (BLK-F0-002: ".NET verifies the 100 signatures"). */
export const MINIMUM_VALID_VECTORS = 100;

export type VectorPlatform = 'android' | 'ios';

export interface VectorDevice {
  platform: VectorPlatform;
  model: string;
  osVersion: string;
  keyStorageLevel: KeyStorageLevel;
  appVersion: string;
}

export interface PositiveVector {
  id: string;
  envelope: unknown;
  /** Canonical JCS text that was signed. */
  jcs: string;
  /** Lowercase hex SHA-256 of `UTF-8(jcs)`. */
  jcsSha256: string;
  /** DER signature, base64url without padding. */
  signature: string;
}

export interface NegativeVector {
  id: string;
  kind: string;
  envelope: unknown;
  signature: string;
  /** Replaces the key of the file (for "genuine signature, other key"). */
  publicKeyJwk?: EcP256PublicJwk;
  expect: 'invalid';
}

export interface VectorFile {
  format: typeof VECTOR_FILE_FORMAT;
  source: 'device';
  generator: string;
  /** RFC 3339 UTC (`yyyy-MM-ddTHH:mm:ssZ`). */
  createdAt: string;
  device: VectorDevice;
  publicKeyJwk: EcP256PublicJwk;
  signatureFormat: 'DER';
  vectors: PositiveVector[];
  negative: NegativeVector[];
}

export interface BuildVectorFileInput {
  generator: string;
  createdAtEpochMs: number;
  device: VectorDevice;
  publicKeyJwk: EcP256PublicJwk;
  vectors: PositiveVector[];
  negative: NegativeVector[];
}

export function buildVectorFile(input: BuildVectorFileInput): VectorFile {
  return {
    format: VECTOR_FILE_FORMAT,
    source: 'device',
    generator: input.generator,
    // Whole seconds: the .NET schema accepts fractions, but the spec example has none.
    createdAt: new Date(input.createdAtEpochMs).toISOString().replace(/\.\d{3}Z$/, 'Z'),
    device: input.device,
    // Only the PUBLIC members: never copy anything else from a key object into an exported file.
    publicKeyJwk: {
      kty: 'EC',
      crv: 'P-256',
      x: input.publicKeyJwk.x,
      y: input.publicKeyJwk.y,
    },
    signatureFormat: 'DER',
    vectors: input.vectors,
    negative: input.negative,
  };
}

/**
 * `model-slug` of the file name: lowercase ASCII letters and digits separated by single hyphens.
 * Accents are not transliterated (not needed for phone models); anything that is not a-z or 0-9 becomes a hyphen.
 */
export function slugifyModel(model: string): string {
  return model
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');
}

/** `device-<platform>-<model-slug>-<yyyymmdd>.json` (the name the .NET and TypeScript tests discover). */
export function deviceVectorFileName(
  platform: VectorPlatform,
  model: string,
  epochMs: number,
): string {
  const slug = slugifyModel(model);
  if (slug.length === 0) {
    throw new Error('The model name must contain at least one letter or digit');
  }
  return `device-${platform}-${slug}-${formatCompactUtcDate(epochMs)}.json`;
}

const DEVICE_FILE_NAME = /^device-(android|ios)-[a-z0-9]+(?:-[a-z0-9]+)*-\d{8}\.json$/;

/**
 * Same layout as tests/vectors/envelope-v1/synthetic.json: the header pretty-printed, one compact line per envelope
 * and JCS text. Valid JSON; `JSON.parse` gives back exactly the object that was passed in.
 */
export function serializeVectorFile(file: VectorFile): string {
  const indent = (text: string, spaces: number): string =>
    text
      .split('\n')
      .map((line, index) => (index === 0 ? line : ' '.repeat(spaces) + line))
      .join('\n');
  const positives = file.vectors
    .map(
      (vector) =>
        `    {\n      "id": ${JSON.stringify(vector.id)},\n      "envelope": ${JSON.stringify(vector.envelope)},\n` +
        `      "jcs": ${JSON.stringify(vector.jcs)},\n      "jcsSha256": ${JSON.stringify(vector.jcsSha256)},\n` +
        `      "signature": ${JSON.stringify(vector.signature)}\n    }`,
    )
    .join(',\n');
  const negatives = file.negative
    .map((negative) => {
      const jwk =
        negative.publicKeyJwk === undefined
          ? ''
          : `      "publicKeyJwk": ${JSON.stringify(negative.publicKeyJwk)},\n`;
      return (
        `    {\n      "id": ${JSON.stringify(negative.id)},\n      "kind": ${JSON.stringify(negative.kind)},\n` +
        `      "envelope": ${JSON.stringify(negative.envelope)},\n      "signature": ${JSON.stringify(negative.signature)},\n` +
        `${jwk}      "expect": "invalid"\n    }`
      );
    })
    .join(',\n');
  return (
    '{\n' +
    `  "format": ${JSON.stringify(file.format)},\n` +
    `  "source": ${JSON.stringify(file.source)},\n` +
    `  "generator": ${JSON.stringify(file.generator)},\n` +
    `  "createdAt": ${JSON.stringify(file.createdAt)},\n` +
    `  "device": ${indent(JSON.stringify(file.device, null, 2), 2)},\n` +
    `  "publicKeyJwk": ${JSON.stringify(file.publicKeyJwk)},\n` +
    `  "signatureFormat": ${JSON.stringify(file.signatureFormat)},\n` +
    `  "vectors": [\n${positives}\n  ],\n` +
    `  "negative": [\n${negatives}\n  ]\n` +
    '}\n'
  );
}

/**
 * Pre-flight check of an export, with the same rules as the .NET schema validation (VectorFileSchema), so a bad file
 * is refused on the phone instead of being discovered later on the computer. Returns the list of problems.
 */
export function checkVectorFile(file: VectorFile, fileName: string): string[] {
  const problems: string[] = [];
  const nameMatch = DEVICE_FILE_NAME.exec(fileName);
  if (nameMatch === null) {
    problems.push(
      `file name "${fileName}" does not match device-<platform>-<model-slug>-<yyyymmdd>.json`,
    );
  } else if (nameMatch[1] !== file.device.platform) {
    problems.push('the platform in the file name differs from device.platform');
  }
  if (file.device.model.trim().length === 0) problems.push('device.model is empty');
  if (file.device.osVersion.trim().length === 0) problems.push('device.osVersion is empty');
  if (file.device.appVersion.trim().length === 0) problems.push('device.appVersion is empty');
  if (file.device.platform === 'android' && file.device.keyStorageLevel === 'SecureEnclave') {
    problems.push('an android device cannot report SecureEnclave');
  }
  if (
    file.device.platform === 'ios' &&
    (file.device.keyStorageLevel === 'StrongBox' || file.device.keyStorageLevel === 'TEE')
  ) {
    problems.push('an ios device cannot report StrongBox or TEE');
  }
  if (file.vectors.length < MINIMUM_VALID_VECTORS) {
    problems.push(
      `only ${String(file.vectors.length)} vectors; at least ${String(MINIMUM_VALID_VECTORS)} are required`,
    );
  }
  const ids = new Set<string>();
  for (const entry of [...file.vectors, ...file.negative]) {
    if (ids.has(entry.id)) problems.push(`duplicated id "${entry.id}"`);
    ids.add(entry.id);
  }
  for (const vector of file.vectors) {
    if (!/^[0-9a-f]{64}$/.test(vector.jcsSha256))
      problems.push(`${vector.id}: jcsSha256 is not 64 lowercase hex characters`);
    if (vector.signature.length === 0) problems.push(`${vector.id}: empty signature`);
  }
  const jwk = file.publicKeyJwk as unknown as Record<string, unknown>;
  if (Object.keys(jwk).some((name) => !['kty', 'crv', 'x', 'y'].includes(name))) {
    problems.push(
      'publicKeyJwk has members other than kty, crv, x and y (a private key member must never be exported)',
    );
  }
  if (file.negative.length < 5) {
    problems.push(
      `only ${String(file.negative.length)} negative vectors; the harness must generate at least 5`,
    );
  }
  return problems;
}

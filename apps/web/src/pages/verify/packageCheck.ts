import { UnreadableEntryError, type ZipPackage } from './zip';

/**
 * The comparison of the files of a package with its manifest in the browser (09 UX-132: "indica qué archivo no coincide"; RF-AUT-004 CA2; BLK-F1-031
 * part 31f): what step 1 of `jornada-verify` says of the entries and the files (`ManifestV1.FileUnion`, `Presence` and `CompareBytes`;
 * `PackageVerifierV1`), and whether the package has the `manifest.jws` that step 2 looks for. The rest of the manifest (its canonical form, its order,
 * its references) and the signature are not checked here: the platform checks the manifest and its signature (`POST /verify/manifests`), and
 * `jornada-verify` does every step.
 *
 * SUPUESTO: the page reads only `v` and `files` of the manifest. The SHA-256 of every file is computed with Web Crypto, which has no incremental hash,
 * so each file is held whole while it is hashed, and one larger than {@link MAX_ENTRY_BYTES} (the default of `jornada-verify`) is not compared
 * (`TooLarge`).
 */

export const MANIFEST_PATH = 'manifest.json';
export const SIGNATURE_PATH = 'manifest.jws';

/** The largest entry the page reads whole: 256 MiB, the default `MaxEntryBytes` of `jornada-verify`. */
export const MAX_ENTRY_BYTES = 256 * 1024 * 1024;

/** The codes of step 1 (and `MissingSignature` of step 2) the page gives, with the names of `jornada-verify-report/v1`, in their order there. */
export const FINDING_CODES = [
  'MissingManifest',
  'DuplicateEntry',
  'CaseCollision',
  'UnreadableEntry',
  'TooLarge',
  'ManifestMalformed',
  'MissingFile',
  'ExtraFile',
  'SizeMismatch',
  'Sha256Mismatch',
  'MissingSignature',
] as const;

export type FindingCode = (typeof FINDING_CODES)[number];

export interface Finding {
  code: FindingCode;
  path: string;
}

/** What the comparison found. */
export interface PackageCheck {
  /** By path (ordinal over UTF-16 code units, as `jornada-verify`), then by code, without repeats. */
  findings: Finding[];
  /** The files of the manifest whose size and SHA-256 matched. */
  matched: number;
  /** The files the manifest lists. */
  listed: number;
  /** The bytes of `manifest.json`, when the package has exactly one that could be read. */
  manifest: Uint8Array | null;
  /** The bytes of `manifest.jws`, when the package has exactly one that could be read. */
  signature: Uint8Array | null;
  /** `manifest.json` is of a version other than 1: its files were not compared. */
  otherVersion: boolean;
}

interface ListedFile {
  path: string;
  sha256: string;
  bytes: number;
}

type ManifestReading =
  { kind: 'v1'; files: ListedFile[] } | { kind: 'otherVersion' } | { kind: 'malformed' };

const strictUtf8 = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true });
const SHA256_HEX = /^[0-9a-f]{64}$/;

/**
 * The files of the manifest of a version 1: `files`, each one with a `path`, a `sha256` (64 hex digits in lowercase) and its `bytes` (a whole number
 * from 0 to 2⁵³ − 1), and no path twice. Anything else of the manifest is not read. A manifest whose `v` is another number is of another version.
 */
export function readManifest(bytes: Uint8Array): ManifestReading {
  let value: unknown;
  try {
    value = JSON.parse(strictUtf8.decode(bytes));
  } catch {
    return { kind: 'malformed' };
  }

  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return { kind: 'malformed' };
  }

  const manifest = value as Record<string, unknown>;
  if (typeof manifest.v === 'number' && manifest.v !== 1) {
    return { kind: 'otherVersion' };
  }

  if (manifest.v !== 1 || !Array.isArray(manifest.files)) {
    return { kind: 'malformed' };
  }

  const files: ListedFile[] = [];
  const seen = new Set<string>();
  for (const item of manifest.files as unknown[]) {
    if (typeof item !== 'object' || item === null) {
      return { kind: 'malformed' };
    }

    const { path, sha256, bytes: size } = item as Record<string, unknown>;
    if (
      typeof path !== 'string' ||
      path === '' ||
      seen.has(path) ||
      typeof sha256 !== 'string' ||
      !SHA256_HEX.test(sha256) ||
      typeof size !== 'number' ||
      !Number.isSafeInteger(size) ||
      size < 0
    ) {
      return { kind: 'malformed' };
    }

    seen.add(path);
    files.push({ path, sha256, bytes: size });
  }

  return { kind: 'v1', files };
}

/** The SHA-256 of some bytes, in 64 hex digits in lowercase. */
export async function sha256Hex(bytes: Uint8Array<ArrayBuffer>): Promise<string> {
  const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
  let hex = '';
  for (const value of digest) {
    hex += value.toString(16).padStart(2, '0');
  }

  return hex;
}

/** The fold of `PackageV1.FoldCase`: ASCII A–Z to a–z, nothing else. */
export function foldCase(path: string): string {
  return path.replace(/[A-Z]/g, (letter) => letter.toLowerCase());
}

function compareOrdinal(left: string, right: string): number {
  return left < right ? -1 : left > right ? 1 : 0;
}

function compareFindings(left: Finding, right: Finding): number {
  return (
    compareOrdinal(left.path, right.path) ||
    FINDING_CODES.indexOf(left.code) - FINDING_CODES.indexOf(right.code)
  );
}

/** The entry `index` whole, up to `limit` bytes: its bytes, or why not (`UnreadableEntry`). A file that cannot be read at all goes through. */
async function readEntry(
  zip: ZipPackage,
  index: number,
  limit: number,
): Promise<Uint8Array<ArrayBuffer> | 'UnreadableEntry'> {
  try {
    return await zip.read(index, limit);
  } catch (error) {
    if (error instanceof UnreadableEntryError) {
      return 'UnreadableEntry';
    }

    throw error;
  }
}

/**
 * Compares the files of a package with its manifest, as step 1 of `jornada-verify`: the entries alone (`DuplicateEntry`, `CaseCollision`), its
 * `manifest.json` (`MissingManifest`, `UnreadableEntry`, `TooLarge`, `ManifestMalformed`), each file of the union of the manifest and the package, in
 * ordinal order (`MissingFile`, `ExtraFile`, `UnreadableEntry`, `SizeMismatch`, `Sha256Mismatch`, and `TooLarge` past {@link MAX_ENTRY_BYTES}), and
 * the presence of `manifest.jws` (`MissingSignature`, `UnreadableEntry`). A path in the package twice is `DuplicateEntry` and is not compared; a
 * `manifest.json` twice is not read. Each file is read once, up to one byte past the size its manifest lists, and dropped once hashed.
 * @throws SourceReadError when the file itself cannot be read.
 */
export async function checkPackage(zip: ZipPackage): Promise<PackageCheck> {
  const findings: Finding[] = [];
  const copies = new Map<string, number>();
  const indexes = new Map<string, number>();
  zip.paths.forEach((path, index) => {
    copies.set(path, (copies.get(path) ?? 0) + 1);
    if (!indexes.has(path)) {
      indexes.set(path, index);
    }
  });

  for (const [path, count] of copies) {
    if (count > 1) {
      findings.push({ code: 'DuplicateEntry', path });
    }
  }

  const folds = new Map<string, string[]>();
  for (const path of copies.keys()) {
    const fold = foldCase(path);
    folds.set(fold, [...(folds.get(fold) ?? []), path]);
  }

  for (const group of folds.values()) {
    if (group.length > 1) {
      findings.push(...group.map((path) => ({ code: 'CaseCollision' as const, path })));
    }
  }

  const once = (path: string): number | null =>
    copies.get(path) === 1 ? (indexes.get(path) ?? null) : null;

  // manifest.json: read whole when the package has exactly one.
  let manifest: Uint8Array | null = null;
  let reading: ManifestReading | null = null;
  const manifestIndex = once(MANIFEST_PATH);
  if (!copies.has(MANIFEST_PATH)) {
    findings.push({ code: 'MissingManifest', path: MANIFEST_PATH });
  } else if (manifestIndex !== null) {
    const bytes = await readEntry(zip, manifestIndex, MAX_ENTRY_BYTES + 1);
    if (bytes === 'UnreadableEntry') {
      findings.push({ code: 'UnreadableEntry', path: MANIFEST_PATH });
    } else if (bytes.length > MAX_ENTRY_BYTES) {
      findings.push({ code: 'TooLarge', path: MANIFEST_PATH });
    } else {
      manifest = bytes;
      reading = readManifest(bytes);
      if (reading.kind === 'malformed') {
        findings.push({ code: 'ManifestMalformed', path: MANIFEST_PATH });
      }
    }
  }

  // manifest.jws: what step 2 needs before it reads the signature.
  let signature: Uint8Array | null = null;
  const signatureIndex = once(SIGNATURE_PATH);
  if (!copies.has(SIGNATURE_PATH)) {
    findings.push({ code: 'MissingSignature', path: SIGNATURE_PATH });
  } else if (signatureIndex !== null) {
    const bytes = await readEntry(zip, signatureIndex, MAX_ENTRY_BYTES + 1);
    if (bytes === 'UnreadableEntry') {
      findings.push({ code: 'UnreadableEntry', path: SIGNATURE_PATH });
    } else if (bytes.length > MAX_ENTRY_BYTES) {
      findings.push({ code: 'TooLarge', path: SIGNATURE_PATH });
    } else {
      signature = bytes;
    }
  }

  let matched = 0;
  const listed = reading?.kind === 'v1' ? reading.files.length : 0;
  if (reading?.kind === 'v1') {
    const files = new Map(reading.files.map((file) => [file.path, file]));
    const union = [...new Set([...files.keys(), ...copies.keys()])].sort(compareOrdinal);
    for (const path of union) {
      const file = files.get(path);
      const count = copies.get(path) ?? 0;
      if (count > 1) {
        // Already a DuplicateEntry: which of them would be compared?
        continue;
      }

      if (file === undefined) {
        if (path !== MANIFEST_PATH && path !== SIGNATURE_PATH) {
          findings.push({ code: 'ExtraFile', path });
        }

        continue;
      }

      const index = once(path);
      if (index === null) {
        findings.push({ code: 'MissingFile', path });
        continue;
      }

      if (file.bytes > MAX_ENTRY_BYTES) {
        findings.push({ code: 'TooLarge', path });
        continue;
      }

      const bytes = await readEntry(zip, index, file.bytes + 1);
      if (bytes === 'UnreadableEntry') {
        findings.push({ code: 'UnreadableEntry', path });
      } else if (bytes.length !== file.bytes) {
        findings.push({ code: 'SizeMismatch', path });
      } else if ((await sha256Hex(bytes)) !== file.sha256) {
        findings.push({ code: 'Sha256Mismatch', path });
      } else {
        matched++;
      }
    }
  }

  const distinct = new Map(
    findings.map((finding) => [`${finding.code}\u0000${finding.path}`, finding]),
  );
  return {
    findings: [...distinct.values()].sort(compareFindings),
    matched,
    listed,
    manifest,
    signature,
    otherVersion: reading?.kind === 'otherVersion',
  };
}

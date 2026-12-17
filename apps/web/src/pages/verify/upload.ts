import { checkPackage, type Finding } from './packageCheck';
import { MAX_BODY_BYTES, verifyManifest, type Verdict } from './verification';
import { NotZipError, SourceReadError, blobSource, readZip } from './zip';

/**
 * What the person chose in the zone of UX-132 ("Sube el manifiesto o el paquete"), and its verification: the package (.zip), read in the browser and
 * compared with its manifest before anything is sent; or its `manifest.json` with its `manifest.jws`, which go to the platform as they are.
 */

/** The files chosen: one package, or a manifest and its signature (by their extensions, since a browser may rename a download). */
export type Choice =
  | { kind: 'package'; file: File }
  | { kind: 'manifest'; manifest: File; signature: File }
  | { kind: 'invalid'; reason: 'count' | 'missingSignature' | 'missingManifest' };

/** The verification of a choice. */
export type PackageOutcome =
  | { kind: 'unsupported' }
  | { kind: 'notZip' }
  | { kind: 'noManifest' }
  | { kind: 'fileError' }
  | { kind: 'otherVersion' }
  /** Some file is not the one of the manifest: nothing was sent. */
  | { kind: 'mismatch'; findings: Finding[] }
  /** The files that could be compared match, but some file is too large for the browser: nothing was sent. */
  | { kind: 'notChecked'; findings: Finding[] }
  /** The answer of the platform; `matched` is how many files matched their manifest (null when only the manifest was chosen). */
  | { kind: 'verdict'; verdict: Verdict; matched: number | null };

const isSignature = (file: File) => file.name.toLowerCase().endsWith('.jws');
const isManifest = (file: File) => file.name.toLowerCase().endsWith('.json');

export function choiceOf(files: readonly File[]): Choice {
  const [first, second] = files;
  if (files.length === 1 && first !== undefined) {
    return isManifest(first)
      ? { kind: 'invalid', reason: 'missingSignature' }
      : isSignature(first)
        ? { kind: 'invalid', reason: 'missingManifest' }
        : { kind: 'package', file: first };
  }

  if (files.length === 2 && first !== undefined && second !== undefined) {
    const manifest = [first, second].find(isManifest);
    const signature = [first, second].find(isSignature);
    if (manifest !== undefined && signature !== undefined) {
      return { kind: 'manifest', manifest, signature };
    }
  }

  return { kind: 'invalid', reason: 'count' };
}

/** Whether this browser has what reading a package needs: `DecompressionStream` and Web Crypto (which needs a secure context, HTTPS). */
export function canReadPackages(): boolean {
  return (
    typeof DecompressionStream === 'function' &&
    typeof crypto !== 'undefined' &&
    typeof (crypto as Partial<Crypto>).subtle?.digest === 'function'
  );
}

/**
 * Verifies a choice. A package is read and compared first: a file that does not match ends it, with every finding and without a request; only a
 * package whose files all match sends its manifest and its signature. `onAsking` says when the request starts.
 */
export async function verifyChoice(
  choice: Exclude<Choice, { kind: 'invalid' }>,
  onAsking: () => void,
): Promise<PackageOutcome> {
  if (choice.kind === 'manifest') {
    return verifyManifestFiles(choice.manifest, choice.signature, onAsking);
  }

  if (!canReadPackages()) {
    return { kind: 'unsupported' };
  }

  try {
    const check = await checkPackage(await readZip(blobSource(choice.file)));
    if (check.findings.some((finding) => finding.code === 'MissingManifest')) {
      return { kind: 'noManifest' };
    }

    if (check.findings.some((finding) => finding.code !== 'TooLarge')) {
      return { kind: 'mismatch', findings: check.findings };
    }

    if (check.otherVersion) {
      return { kind: 'otherVersion' };
    }

    if (check.findings.length > 0 || check.manifest === null || check.signature === null) {
      return { kind: 'notChecked', findings: check.findings };
    }

    onAsking();
    return {
      kind: 'verdict',
      verdict: await verifyManifest(check.manifest, check.signature),
      matched: check.matched,
    };
  } catch (error) {
    if (error instanceof NotZipError) {
      return { kind: 'notZip' };
    }

    if (error instanceof SourceReadError) {
      return { kind: 'fileError' };
    }

    throw error;
  }
}

async function verifyManifestFiles(
  manifest: File,
  signature: File,
  onAsking: () => void,
): Promise<PackageOutcome> {
  // Neither fits a body of the API: not read, not sent.
  if (manifest.size > MAX_BODY_BYTES || signature.size > MAX_BODY_BYTES) {
    return { kind: 'verdict', verdict: { kind: 'tooLarge' }, matched: null };
  }

  let bytes: [Uint8Array, Uint8Array];
  try {
    bytes = await Promise.all([
      blobSource(manifest).read(0, manifest.size),
      blobSource(signature).read(0, signature.size),
    ]);
  } catch {
    return { kind: 'fileError' };
  }

  onAsking();
  return { kind: 'verdict', verdict: await verifyManifest(...bytes), matched: null };
}

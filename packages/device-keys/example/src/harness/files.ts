import { File, Paths } from 'expo-file-system';

/** A `file://` URI for an absolute path (expo-sqlite reports plain paths; expo-file-system wants URIs). */
export function toFileUri(pathOrUri: string): string {
  return pathOrUri.startsWith('file://') ? pathOrUri : `file://${pathOrUri}`;
}

/** URI of a file of the document directory (for the share sheet). */
export function documentUri(name: string): string {
  return new File(Paths.document, name).uri;
}

/** Writes `text` (UTF-8) to `name` inside the app's document directory, replacing the file, and returns its URI. */
export async function writeDocument(name: string, text: string): Promise<string> {
  const file = new File(Paths.document, name);
  file.create({ overwrite: true });
  await file.write(text);
  return file.uri;
}

/** Reads a text file of the document directory; `null` if it does not exist. */
export async function readDocument(name: string): Promise<string | null> {
  const file = new File(Paths.document, name);
  return file.exists ? file.text() : null;
}

export interface FileBytes {
  exists: boolean;
  size: number;
  bytes: Uint8Array;
}

/** Whole content of a (small) file, for the "no plaintext in the encrypted database" check. */
export async function readFileBytes(pathOrUri: string): Promise<FileBytes> {
  const file = new File(toFileUri(pathOrUri));
  if (!file.exists) {
    return { exists: false, size: 0, bytes: new Uint8Array(0) };
  }
  const bytes = await file.bytes();
  return { exists: true, size: bytes.length, bytes };
}

/**
 * The reader of the ZIP of an evidence package in the browser (09 UX-132, BLK-F1-031 part 31f): the rules of `jornada-verify` (ADR-IMP-012 point 14;
 * `src/Tools/Jornada.Verifier/PackageZip.cs`, and `zip_source` of the Python verifier), with `DecompressionStream('deflate-raw')` and no package of npm.
 * Nothing is extracted and nothing leaves the browser: each entry is read from the file the person chose, as far as it is asked for.
 *
 * The archive, or nothing ({@link NotZipError}): an end of central directory record that ends exactly at the end of the file (after its comment), on a
 * single disk; with Zip64, its locator and record, which agree with the end record; the central directory ends exactly where those records begin and
 * holds exactly the records they announce; every extra field fills its record exactly, with at most one Zip64 field that carries the values its record
 * marks; every entry on disk 0; a name with the UTF-8 flag (bit 11) is strict UTF-8, any other is code page 437. A name that ends in `/` is a folder
 * and is left out; a repeated name is listed twice.
 *
 * An entry, or {@link UnreadableEntryError} when it is read: not encrypted nor patched (bits 0, 5 and 6, in the central directory and in its local
 * header); stored or Deflate, the same method in its local header; stored with the same compressed size as its size; without the Info-ZIP Unicode Path
 * field (another tool would show another name); its local header with its signature and the same name; its data before the central directory. Its
 * reading gives at most its size; only a reading that asks for more than its size also checks its end (nothing more, and its CRC-32). Deflate is never
 * inflated much further than asked (a decompression bomb costs what it is asked for): the compressed bytes go in pieces of {@link FEED_BYTES}.
 * SUPUESTO: bytes after the end of a Deflate make its entry unreadable, as the Compression Streams standard says (Chromium and Node 24 reject them):
 * stricter than `jornada-verify`, which stops at that end, and never laxer. The writer of the packages leaves nothing after it.
 */

/** Random access to the bytes of a package: the file the person chose, or bytes in memory in the tests. */
export interface ByteSource {
  readonly size: number;
  /** Exactly `length` bytes from `offset`, which the reader keeps inside the file. */
  read(offset: number, length: number): Promise<Uint8Array<ArrayBuffer>>;
}

/** The file is not a ZIP that this reader accepts, whatever entry is asked for. */
export class NotZipError extends Error {
  constructor(why: string) {
    super(`The file is not a ZIP that can be read: ${why}.`);
    this.name = 'NotZipError';
  }
}

/** An entry of the ZIP cannot be read (rules of an entry, a damaged Deflate, another length or CRC-32). The rest of the archive still can. */
export class UnreadableEntryError extends Error {
  constructor(why: string) {
    super(why);
    this.name = 'UnreadableEntryError';
  }
}

/** The file itself could not be read (the browser refused it, or it changed while it was read): no rule of the ZIP, the file. */
export class SourceReadError extends Error {
  constructor(cause: unknown) {
    super('The file could not be read.');
    this.name = 'SourceReadError';
    (this as { cause?: unknown }).cause = cause;
  }
}

/** A ZIP that was read: the names of its entries, folders left out, in the order of its central directory, and the reading of each. */
export interface ZipPackage {
  readonly paths: readonly string[];
  /**
   * The bytes of entry `index`, at most `limit` (and at most its size). When `limit` is more than its size, the reading also checks the end of the
   * entry: nothing more than its size and its CRC-32.
   * @throws UnreadableEntryError, SourceReadError
   */
  read(index: number, limit: number): Promise<Uint8Array<ArrayBuffer>>;
}

/** The bytes of an array, without a copy. */
export function bytesSource(bytes: Uint8Array<ArrayBuffer>): ByteSource {
  return {
    size: bytes.length,
    read: (offset, length) => Promise.resolve(bytes.subarray(offset, offset + length)),
  };
}

/** The bytes of a `File` (a `Blob`), a slice at a time. */
export function blobSource(blob: Blob): ByteSource {
  return {
    size: blob.size,
    read: async (offset, length) =>
      new Uint8Array(await blob.slice(offset, offset + length).arrayBuffer()),
  };
}

const LOCAL_HEADER_SIGNATURE = 0x04034b50;
const CENTRAL_HEADER_SIGNATURE = 0x02014b50;
const END_SIGNATURE = 0x06054b50;
const ZIP64_END_SIGNATURE = 0x06064b50;
const ZIP64_LOCATOR_SIGNATURE = 0x07064b50;
const END_LENGTH = 22;
const ZIP64_LOCATOR_LENGTH = 20;
const ZIP64_END_LENGTH = 56;
const CENTRAL_HEADER_LENGTH = 46;
const LOCAL_HEADER_LENGTH = 30;
const MAX_COMMENT_LENGTH = 0xffff;
const ZIP64_FIELD = 0x0001;
const UNICODE_PATH_FIELD = 0x7075;
const UTF8_FLAG = 1 << 11;
const ENCRYPTED_OR_PATCHED_FLAGS = (1 << 0) | (1 << 5) | (1 << 6);
const STORED = 0;
const DEFLATED = 8;
const MARKER16 = 0xffff;
const MARKER32 = 0xffffffff;
const MAX_INT32 = 0x7fffffff;
const MAX_INT64 = 0x7fffffffffffffffn;

/** The compressed bytes are read from the file in blocks that grow from 16 KiB to 1 MiB, and go to the decompressor in pieces of 16 KiB. */
const FIRST_BLOCK_BYTES = 16 * 1024;
const LAST_BLOCK_BYTES = 1024 * 1024;
export const FEED_BYTES = 16 * 1024;

// The upper half of code page 437 (0x80 to 0xFF); its lower half is ASCII. The same table as Python's codec cp437 and .NET's code page 437.
const CP437_UPPER =
  'ÇüéâäàåçêëèïîìÄÅÉæÆôöòûùÿÖÜ¢£¥₧ƒáíóúñÑªº¿⌐¬½¼¡«»░▒▓│┤╡╢╖╕╣║╗╝╜╛┐└┴┬├─┼╞╟╚╔╩╦╠═╬╧╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀αßΓπΣσµτΦΘΩδ∞φε∩≡±≥≤⌠⌡÷≈°∙·√ⁿ²■ ';

const strictUtf8 = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true });

/** A record of the central directory, its sizes and offset already resolved with its Zip64 field. A size past 2⁵³ − 1 is Infinity. */
interface Entry {
  name: string;
  rawName: Uint8Array;
  flags: number;
  method: number;
  crc32: number;
  compressedSize: number;
  size: number;
  localHeader: number;
  unicodePath: boolean;
}

/**
 * Reads the central directory of a ZIP.
 * @throws NotZipError, SourceReadError
 */
export async function readZip(source: ByteSource): Promise<ZipPackage> {
  const { directoryOffset, records } = await readDirectory(source);
  const files = records.filter((record) => !record.name.endsWith('/'));
  return {
    paths: files.map((record) => record.name),
    read: (index, limit) => {
      const entry = files[index];
      if (entry === undefined) {
        return Promise.reject(new RangeError(`The ZIP has no entry ${String(index)}.`));
      }

      return readEntry(source, directoryOffset, entry, limit);
    },
  };
}

async function readAt(
  source: ByteSource,
  offset: number,
  length: number,
): Promise<Uint8Array<ArrayBuffer>> {
  let bytes: Uint8Array<ArrayBuffer>;
  try {
    bytes = await source.read(offset, length);
  } catch (error) {
    throw new SourceReadError(error);
  }

  if (bytes.length !== length) {
    throw new SourceReadError(new Error('The file is shorter than it was.'));
  }

  return bytes;
}

async function readDirectory(
  source: ByteSource,
): Promise<{ directoryOffset: number; records: Entry[] }> {
  const length = source.size;
  if (length < END_LENGTH) {
    throw new NotZipError('it is shorter than an end of central directory record');
  }

  const tailLength = Math.min(length, END_LENGTH + MAX_COMMENT_LENGTH);
  const tail = await readAt(source, length - tailLength, tailLength);
  let at = -1;
  for (let index = tailLength - END_LENGTH; index >= 0; index--) {
    if (
      u32(tail, index) === END_SIGNATURE &&
      u16(tail, index + 20) === tailLength - index - END_LENGTH
    ) {
      at = index;
      break;
    }
  }

  if (at < 0) {
    throw new NotZipError('no end of central directory record ends at the end of the file');
  }

  const endOffset = length - tailLength + at;
  const count16 = u16(tail, at + 10);
  const size32 = u32(tail, at + 12);
  const offset32 = u32(tail, at + 16);
  if (u16(tail, at + 4) !== 0 || u16(tail, at + 6) !== 0 || u16(tail, at + 8) !== count16) {
    throw new NotZipError('it spans more than one disk');
  }

  let count = count16;
  let size = size32;
  let offset = offset32;
  let directoryEnd = endOffset;
  const locator =
    endOffset >= ZIP64_LOCATOR_LENGTH
      ? await readAt(source, endOffset - ZIP64_LOCATOR_LENGTH, ZIP64_LOCATOR_LENGTH)
      : null;
  if (locator !== null && u32(locator, 0) === ZIP64_LOCATOR_SIGNATURE) {
    const recordOffset = u64(locator, 8);
    if (u32(locator, 4) !== 0 || u32(locator, 16) !== 1) {
      throw new NotZipError('its Zip64 locator names another disk');
    }

    if (
      endOffset < ZIP64_LOCATOR_LENGTH + ZIP64_END_LENGTH ||
      recordOffset > endOffset - ZIP64_LOCATOR_LENGTH - ZIP64_END_LENGTH
    ) {
      throw new NotZipError('its Zip64 locator points outside the file');
    }

    // The record is its 12 first bytes and the size it gives, which ends at the locator.
    const record = await readAt(source, recordOffset, ZIP64_END_LENGTH);
    if (
      u32(record, 0) !== ZIP64_END_SIGNATURE ||
      u64(record, 4) !== endOffset - ZIP64_LOCATOR_LENGTH - recordOffset - 12
    ) {
      throw new NotZipError(
        'its Zip64 end of central directory record does not end at the locator',
      );
    }

    const total = u64(record, 32);
    const size64 = u64(record, 40);
    const offset64 = u64(record, 48);
    if (u32(record, 16) !== 0 || u32(record, 20) !== 0 || u64(record, 24) !== total) {
      throw new NotZipError('it spans more than one disk');
    }

    if (
      (count16 !== MARKER16 && count16 !== total) ||
      (size32 !== MARKER32 && size32 !== size64) ||
      (offset32 !== MARKER32 && offset32 !== offset64)
    ) {
      throw new NotZipError('its end of central directory record and its Zip64 record disagree');
    }

    if (total > MAX_INT32 || size64 > length || offset64 > length) {
      throw new NotZipError('its Zip64 record has values outside the file');
    }

    count = total;
    size = size64;
    offset = offset64;
    directoryEnd = recordOffset;
  } else if (count16 === MARKER16 || size32 === MARKER32 || offset32 === MARKER32) {
    throw new NotZipError(
      'its end of central directory record has Zip64 markers and there is no Zip64 record',
    );
  }

  if (offset + size !== directoryEnd || size > MAX_INT32) {
    throw new NotZipError('its central directory does not end where the end record begins');
  }

  const directory = await readAt(source, offset, size);
  const records: Entry[] = [];
  let position = 0;
  for (let index = 0; index < count; index++) {
    const [record, next] = readRecord(directory, position);
    records.push(record);
    position = next;
  }

  if (position !== directory.length) {
    throw new NotZipError('its central directory has bytes after the records it announces');
  }

  return { directoryOffset: offset, records };
}

function readRecord(directory: Uint8Array, position: number): [Entry, number] {
  if (
    directory.length - position < CENTRAL_HEADER_LENGTH ||
    u32(directory, position) !== CENTRAL_HEADER_SIGNATURE
  ) {
    throw new NotZipError('a record of its central directory is cut or has no signature');
  }

  const flags = u16(directory, position + 8);
  const method = u16(directory, position + 10);
  const crc32 = u32(directory, position + 16);
  let compressedSize = u32(directory, position + 20);
  let size = u32(directory, position + 24);
  const nameLength = u16(directory, position + 28);
  const extraLength = u16(directory, position + 30);
  const commentLength = u16(directory, position + 32);
  let disk = u16(directory, position + 34);
  let localHeader = u32(directory, position + 42);
  const start = position + CENTRAL_HEADER_LENGTH;
  if (directory.length - start < nameLength + extraLength + commentLength) {
    throw new NotZipError('a record of its central directory is cut');
  }

  const rawName = directory.slice(start, start + nameLength);
  const extra = directory.subarray(start + nameLength, start + nameLength + extraLength);
  let zip64 = false;
  let unicodePath = false;
  for (let at = 0; at < extra.length;) {
    if (extra.length - at < 4 || extra.length - at - 4 < u16(extra, at + 2)) {
      throw new NotZipError('an extra field of its central directory is cut');
    }

    const id = u16(extra, at);
    const data = extra.subarray(at + 4, at + 4 + u16(extra, at + 2));
    at += 4 + data.length;
    if (id === UNICODE_PATH_FIELD) {
      unicodePath = true;
    } else if (id === ZIP64_FIELD) {
      if (zip64) {
        throw new NotZipError('a record of its central directory has two Zip64 fields');
      }

      zip64 = true;
      const values = { read: 0 };
      size = size === MARKER32 ? zip64Value(data, values, 8) : size;
      compressedSize = compressedSize === MARKER32 ? zip64Value(data, values, 8) : compressedSize;
      localHeader = localHeader === MARKER32 ? zip64Value(data, values, 8) : localHeader;
      disk = disk === MARKER16 ? zip64Value(data, values, 4) : disk;
    }
  }

  if (
    !zip64 &&
    (size === MARKER32 ||
      compressedSize === MARKER32 ||
      localHeader === MARKER32 ||
      disk === MARKER16)
  ) {
    throw new NotZipError('a record of its central directory has Zip64 markers and no Zip64 field');
  }

  if (disk !== 0) {
    throw new NotZipError('an entry is on another disk');
  }

  let name: string;
  if ((flags & UTF8_FLAG) !== 0) {
    try {
      name = strictUtf8.decode(rawName);
    } catch {
      throw new NotZipError('a name marked as UTF-8 is not UTF-8');
    }
  } else {
    name = cp437(rawName);
  }

  const entry: Entry = {
    name,
    rawName,
    flags,
    method,
    crc32,
    compressedSize,
    size,
    localHeader,
    unicodePath,
  };
  return [entry, start + nameLength + extraLength + commentLength];
}

// A value of the Zip64 field: the next 8 (or 4) bytes, which must be there and fit in a signed 64-bit integer (as in the .NET reader). One past
// 2⁵³ − 1 is Infinity: no file of a browser is that large, so it is outside the file wherever it is compared.
function zip64Value(data: Uint8Array, values: { read: number }, width: 4 | 8): number {
  if (data.length - values.read < width) {
    throw new NotZipError('a Zip64 field lacks a value its record marks');
  }

  const value =
    width === 8
      ? new DataView(data.buffer, data.byteOffset, data.byteLength).getBigUint64(values.read, true)
      : BigInt(u32(data, values.read));
  values.read += width;
  if (value > MAX_INT64) {
    throw new NotZipError('a Zip64 value is out of range');
  }

  return value > BigInt(Number.MAX_SAFE_INTEGER) ? Infinity : Number(value);
}

async function readEntry(
  source: ByteSource,
  directoryOffset: number,
  entry: Entry,
  limit: number,
): Promise<Uint8Array<ArrayBuffer>> {
  if ((entry.flags & ENCRYPTED_OR_PATCHED_FLAGS) !== 0) {
    throw new UnreadableEntryError('The entry is encrypted or holds patched data.');
  }

  if (entry.method !== STORED && entry.method !== DEFLATED) {
    throw new UnreadableEntryError(
      'The entry is compressed with a method other than stored or Deflate.',
    );
  }

  if (entry.method === STORED && entry.compressedSize !== entry.size) {
    throw new UnreadableEntryError('A stored entry has another compressed size than its size.');
  }

  if (entry.unicodePath) {
    throw new UnreadableEntryError(
      'The entry has an Info-ZIP Unicode Path field: a tool that honors it shows another name.',
    );
  }

  if (entry.localHeader > directoryOffset - LOCAL_HEADER_LENGTH) {
    throw new UnreadableEntryError(
      'The local header of the entry is not before the central directory.',
    );
  }

  const header = await readAt(source, entry.localHeader, LOCAL_HEADER_LENGTH);
  const nameLength = u16(header, 26);
  const dataOffset = entry.localHeader + LOCAL_HEADER_LENGTH + nameLength + u16(header, 28);
  if (
    u32(header, 0) !== LOCAL_HEADER_SIGNATURE ||
    (u16(header, 6) & ENCRYPTED_OR_PATCHED_FLAGS) !== 0 ||
    u16(header, 8) !== entry.method
  ) {
    throw new UnreadableEntryError(
      'The local header of the entry is not the one of its central directory record.',
    );
  }

  if (dataOffset > directoryOffset || entry.compressedSize > directoryOffset - dataOffset) {
    throw new UnreadableEntryError(
      'The data of the entry does not end before the central directory.',
    );
  }

  const localName = await readAt(source, entry.localHeader + LOCAL_HEADER_LENGTH, nameLength);
  if (!sameBytes(localName, entry.rawName)) {
    throw new UnreadableEntryError(
      'The local header of the entry has another name than its central directory record.',
    );
  }

  const want = Math.max(0, Math.min(limit, entry.size));
  const checkEnd = limit > entry.size;
  if (entry.method === STORED) {
    // Stored: its compressed size is its size, so nothing more can follow; the end is its CRC-32.
    const data = await readAt(source, dataOffset, want);
    if (checkEnd && crc32(data) !== entry.crc32) {
      throw new UnreadableEntryError(
        'The CRC-32 of the entry is not the one of its central directory record.',
      );
    }

    return data;
  }

  const data = await inflate(
    source,
    dataOffset,
    entry.compressedSize,
    checkEnd ? entry.size + 1 : want,
  );
  if (!checkEnd) {
    if (data.length < want) {
      throw new UnreadableEntryError('The data of the entry ends before its size.');
    }

    return data.subarray(0, want);
  }

  if (data.length > entry.size) {
    throw new UnreadableEntryError('The data of the entry is longer than its size.');
  }

  if (data.length < entry.size) {
    throw new UnreadableEntryError('The data of the entry ends before its size.');
  }

  if (crc32(data) !== entry.crc32) {
    throw new UnreadableEntryError(
      'The CRC-32 of the entry is not the one of its central directory record.',
    );
  }

  return data;
}

/**
 * Inflates the raw Deflate of `compressedSize` bytes at `offset` until it gives `enough` bytes or ends: the bytes it gave (at least `enough` when it
 * did not end first, a few more at most). A Deflate that is damaged or cut is an {@link UnreadableEntryError}; a file that cannot be read, a
 * {@link SourceReadError}.
 */
async function inflate(
  source: ByteSource,
  offset: number,
  compressedSize: number,
  enough: number,
): Promise<Uint8Array<ArrayBuffer>> {
  if (enough === 0) {
    return new Uint8Array(0);
  }

  const stream = new DecompressionStream('deflate-raw');
  const writer = stream.writable.getWriter();
  const reader = stream.readable.getReader();
  // Shared with the feeding below, which runs while the reading waits.
  const shared: { stopped: boolean; sourceError: SourceReadError | null } = {
    stopped: false,
    sourceError: null,
  };
  // A function, so that each check reads the flag the reading may have set while the feeding waited.
  const stopped = () => shared.stopped;
  const feeding = (async () => {
    try {
      let fed = 0;
      let block = FIRST_BLOCK_BYTES;
      while (fed < compressedSize && !stopped()) {
        const length = Math.min(block, compressedSize - fed);
        const bytes = await readAt(source, offset + fed, length);
        fed += length;
        block = Math.min(block * 2, LAST_BLOCK_BYTES);
        for (let at = 0; at < bytes.length && !stopped(); at += FEED_BYTES) {
          await writer.write(bytes.subarray(at, at + FEED_BYTES));
        }
      }

      if (!stopped()) {
        await writer.close();
      }
    } catch (error) {
      if (error instanceof SourceReadError) {
        shared.sourceError = error;
      }

      // The reader learns it from the stream (a damaged Deflate), or it already stopped; the abort ends the stream either way.
      await writer.abort(error).catch(() => undefined);
    }
  })();

  const chunks: Uint8Array<ArrayBuffer>[] = [];
  let total = 0;
  try {
    for (;;) {
      const { done, value } = await reader.read();
      if (done) {
        break;
      }

      chunks.push(value);
      total += value.length;
      if (total >= enough) {
        shared.stopped = true;
        await reader.cancel().catch(() => undefined);
        break;
      }
    }
  } catch (error) {
    shared.stopped = true;
    await feeding;
    if (shared.sourceError !== null) {
      throw shared.sourceError;
    }

    throw new UnreadableEntryError(
      `The Deflate of the entry cannot be inflated: ${error instanceof Error ? error.name : 'error'}.`,
    );
  }

  await feeding;
  if (shared.sourceError !== null) {
    throw shared.sourceError;
  }

  return concat(chunks, total);
}

function concat(
  chunks: readonly Uint8Array<ArrayBuffer>[],
  total: number,
): Uint8Array<ArrayBuffer> {
  if (chunks.length === 1 && chunks[0] !== undefined) {
    return chunks[0];
  }

  const bytes = new Uint8Array(total);
  let at = 0;
  for (const chunk of chunks) {
    bytes.set(chunk, at);
    at += chunk.length;
  }

  return bytes;
}

function cp437(bytes: Uint8Array): string {
  let text = '';
  for (const value of bytes) {
    text += value < 0x80 ? String.fromCharCode(value) : CP437_UPPER.charAt(value - 0x80);
  }

  return text;
}

function sameBytes(left: Uint8Array, right: Uint8Array): boolean {
  if (left.length !== right.length) {
    return false;
  }

  for (let index = 0; index < left.length; index++) {
    if (left[index] !== right[index]) {
      return false;
    }
  }

  return true;
}

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let index = 0; index < 256; index++) {
    let value = index;
    for (let bit = 0; bit < 8; bit++) {
      value = (value & 1) !== 0 ? 0xedb88320 ^ (value >>> 1) : value >>> 1;
    }

    table[index] = value >>> 0;
  }

  return table;
})();

/** The CRC-32 of ZIP (ISO 3309, the polynomial 0xEDB88320 reflected). */
export function crc32(bytes: Uint8Array): number {
  let running = 0xffffffff;
  for (const value of bytes) {
    running = (CRC_TABLE[(running ^ value) & 0xff] ?? 0) ^ (running >>> 8);
  }

  return (running ^ 0xffffffff) >>> 0;
}

function u16(bytes: Uint8Array, at: number): number {
  return (bytes[at] ?? 0) | ((bytes[at + 1] ?? 0) << 8);
}

function u32(bytes: Uint8Array, at: number): number {
  return (u16(bytes, at) | (u16(bytes, at + 2) << 16)) >>> 0;
}

// A 64-bit value; one past 2⁵³ − 1 is Infinity, which no offset or size of a file of a browser reaches.
function u64(bytes: Uint8Array, at: number): number {
  const high = u32(bytes, at + 4);
  const low = u32(bytes, at);
  return high >= 0x200000 ? Infinity : high * 0x100000000 + low;
}

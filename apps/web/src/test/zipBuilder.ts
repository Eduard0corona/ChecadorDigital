import { crc32, deflateRawSync } from 'node:zlib';

/**
 * A ZIP written byte by byte, for the tests of the reader of the page UX-132 (BLK-F1-031 part 31f): the same bytes as `_zip_build` of the Python
 * verifier (`tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py`) and the `ZipBuilder` of the C# tests. Each entry can break a rule: its
 * method (8 by default), flags, CRC-32, sizes, compressed bytes, the name, flags and method of its local header, the extra field of its central
 * directory and its disk. `zip64` writes every size and offset in Zip64 fields and records.
 */
export interface ZipEntrySpec {
  name: Uint8Array | string;
  data?: Uint8Array;
  method?: number;
  flags?: number;
  crc?: number;
  csize?: number;
  usize?: number;
  compressed?: Uint8Array;
  localName?: Uint8Array;
  localFlags?: number;
  localMethod?: number;
  extra?: Uint8Array;
  disk?: number;
}

export interface ZipOptions {
  comment?: Uint8Array;
  zip64?: boolean;
  suffix?: Uint8Array;
  entriesOnDisk?: number;
}

export const STORED = 0;
export const DEFLATED = 8;
export const UTF8_FLAG = 1 << 11;
const LOCAL = 0x04034b50;
const CENTRAL = 0x02014b50;
const END = 0x06054b50;
const ZIP64_END = 0x06064b50;
const ZIP64_LOCATOR = 0x07064b50;
const MARKER16 = 0xffff;
const MARKER32 = 0xffffffff;

/** Packs little-endian values: `H` 2 bytes, `I` 4, `Q` 8 and `B` 1, as `struct.pack('<…')`. */
export function pack(format: string, ...values: (number | bigint)[]): Uint8Array<ArrayBuffer> {
  const widths: Record<string, number> = { B: 1, H: 2, I: 4, Q: 8 };
  const letters = Array.from(format);
  const length = letters.reduce((total, letter) => total + (widths[letter] ?? 0), 0);
  const bytes = new Uint8Array(length);
  const view = new DataView(bytes.buffer);
  let at = 0;
  letters.forEach((letter, index) => {
    const value = values[index] ?? 0;
    if (letter === 'B') {
      view.setUint8(at, Number(value));
    } else if (letter === 'H') {
      view.setUint16(at, Number(value), true);
    } else if (letter === 'I') {
      view.setUint32(at, Number(value), true);
    } else {
      view.setBigUint64(at, BigInt(value), true);
    }

    at += widths[letter] ?? 0;
  });
  return bytes;
}

export function concatBytes(...parts: Uint8Array[]): Uint8Array<ArrayBuffer> {
  const bytes = new Uint8Array(parts.reduce((total, part) => total + part.length, 0));
  let at = 0;
  for (const part of parts) {
    bytes.set(part, at);
    at += part.length;
  }

  return bytes;
}

export const utf8 = (text: string): Uint8Array<ArrayBuffer> =>
  new Uint8Array(Buffer.from(text, 'utf8'));

/** Raw Deflate at level 9, as `zlib.compressobj(9, zlib.DEFLATED, -15)`. */
export const deflate = (data: Uint8Array): Uint8Array<ArrayBuffer> =>
  new Uint8Array(deflateRawSync(data, { level: 9 }));

export const crcOf = (data: Uint8Array): number => crc32(data);

export function buildZip(
  entries: readonly ZipEntrySpec[],
  options: ZipOptions = {},
): Uint8Array<ArrayBuffer> {
  const {
    comment = new Uint8Array(0),
    zip64 = false,
    suffix = new Uint8Array(0),
    entriesOnDisk,
  } = options;
  const out: Uint8Array[] = [];
  const records: Uint8Array[] = [];
  let length = 0;
  for (const entry of entries) {
    const name = typeof entry.name === 'string' ? utf8(entry.name) : entry.name;
    const data = entry.data ?? new Uint8Array(0);
    const method = entry.method ?? DEFLATED;
    const flags = entry.flags ?? 0;
    const compressed = entry.compressed ?? (method === DEFLATED ? deflate(data) : data);
    const crc = entry.crc ?? crcOf(data);
    const csize = entry.csize ?? compressed.length;
    const usize = entry.usize ?? data.length;
    const offset = length;
    const localName = entry.localName ?? name;
    let extra = entry.extra ?? new Uint8Array(0);
    const sizes = zip64 ? [MARKER32, MARKER32, MARKER32] : [csize, usize, offset];
    if (zip64) {
      extra = concatBytes(pack('HHQQQ', 1, 24, usize, csize, offset), extra);
    }

    const local = concatBytes(
      pack(
        'IHHHHHIIIHH',
        LOCAL,
        20,
        entry.localFlags ?? flags,
        entry.localMethod ?? method,
        0,
        0x21,
        crc,
        sizes[0] ?? 0,
        sizes[1] ?? 0,
        localName.length,
        0,
      ),
      localName,
      compressed,
    );
    out.push(local);
    length += local.length;
    records.push(
      concatBytes(
        pack(
          'IHHHHHHIIIHHHHHII',
          CENTRAL,
          zip64 ? 45 : 20,
          zip64 ? 45 : 20,
          flags,
          method,
          0,
          0x21,
          crc,
          sizes[0] ?? 0,
          sizes[1] ?? 0,
          name.length,
          extra.length,
          0,
          entry.disk ?? 0,
          0,
          0,
          sizes[2] ?? 0,
        ),
        name,
        extra,
      ),
    );
  }

  const directoryOffset = length;
  const directory = concatBytes(...records);
  const count = entriesOnDisk ?? entries.length;
  const tail: Uint8Array[] = [directory];
  if (zip64) {
    const recordOffset = directoryOffset + directory.length;
    tail.push(
      pack(
        'IQHHIIQQQQ',
        ZIP64_END,
        44,
        45,
        45,
        0,
        0,
        count,
        count,
        directory.length,
        directoryOffset,
      ),
    );
    tail.push(pack('IIQI', ZIP64_LOCATOR, 0, recordOffset, 1));
    tail.push(pack('IHHHHIIH', END, 0, 0, MARKER16, MARKER16, MARKER32, MARKER32, comment.length));
  } else {
    tail.push(
      pack('IHHHHIIH', END, 0, 0, count, count, directory.length, directoryOffset, comment.length),
    );
  }

  return concatBytes(...out, ...tail, comment, suffix);
}

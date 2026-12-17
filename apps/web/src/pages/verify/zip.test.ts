import { describe, expect, it } from 'vitest';
import {
  DEFLATED,
  STORED,
  UTF8_FLAG,
  buildZip,
  concatBytes,
  crcOf,
  deflate,
  pack,
  utf8,
  type ZipEntrySpec,
} from '../../test/zipBuilder';
import {
  NotZipError,
  SourceReadError,
  UnreadableEntryError,
  blobSource,
  bytesSource,
  crc32,
  readZip,
  type ByteSource,
} from './zip';

// The rules of the ZIP of jornada-verify (ADR-IMP-012 point 14) on ZIPs written byte by byte: the same cases, with the same names, as _zip_rule_cases of
// the Python verifier and ZipRuleTests of tests/Jornada.Verifier.Cli.Tests (BLK-F1-031 part 31f), with the same results but one (bytes after the end of
// a Deflate, below).

const text = utf8('contenido de prueba\n'.repeat(20));
const entry: ZipEntrySpec = { name: 'a.txt', data: text };
const deflated = deflate(text);
const damaged = concatBytes(new Uint8Array([0xff]), deflated.subarray(1));
const end = pack('IHHHHIIH', 0x06054b50, 0, 0, 0, 0, 0, 0, 0);
const one = buildZip([entry]);
const bytes = (...values: number[]) => new Uint8Array(values);

/** Null: not a ZIP that can be read; otherwise each entry with its bytes, or null when it cannot be read. */
type Expected = [string, Uint8Array | null][] | null;

// The bytes as numbers: the arrays the decompressor gives can be of another realm than the ones of the test (jsdom).
const plain = (value: Uint8Array) => [...value];
const plainAll = (expected: Expected) =>
  expected?.map(([path, value]) => [path, value === null ? null : plain(value)]) ?? null;

const cases: [string, Uint8Array<ArrayBuffer>, Expected][] = [
  [
    'stored and deflated',
    buildZip([
      { ...entry, method: STORED },
      { name: 'b/c.txt', data: text },
    ]),
    [
      ['a.txt', text],
      ['b/c.txt', text],
    ],
  ],
  ['empty archive', end, []],
  [
    'empty entry',
    buildZip([
      { name: 'vacio', data: new Uint8Array(0) },
      { name: 'vacio2', data: new Uint8Array(0), method: STORED },
    ]),
    [
      ['vacio', new Uint8Array(0)],
      ['vacio2', new Uint8Array(0)],
    ],
  ],
  [
    'name without the UTF-8 flag is code page 437',
    buildZip([{ ...entry, name: concatBytes(bytes(0x80, 0xa4, 0xe1), utf8('.txt')) }]),
    [['Çñß.txt', text]],
  ],
  [
    'name with the UTF-8 flag',
    buildZip([{ ...entry, name: 'ñ.txt', flags: UTF8_FLAG }]),
    [['ñ.txt', text]],
  ],
  [
    'name with the UTF-8 flag that is not UTF-8',
    buildZip([{ ...entry, name: concatBytes(bytes(0xa4), utf8('.txt')), flags: UTF8_FLAG }]),
    null,
  ],
  [
    'name with the UTF-8 flag that encodes a surrogate',
    buildZip([
      { ...entry, name: concatBytes(bytes(0xed, 0xa0, 0x80), utf8('.txt')), flags: UTF8_FLAG },
    ]),
    null,
  ],
  [
    'name with the UTF-8 flag in an overlong form',
    buildZip([{ ...entry, name: concatBytes(bytes(0xc0, 0xaf), utf8('.txt')), flags: UTF8_FLAG }]),
    null,
  ],
  [
    'entries of directories are left out',
    buildZip([
      { name: 'd/', data: new Uint8Array(0) },
      { ...entry, name: 'd/a.txt' },
    ]),
    [['d/a.txt', text]],
  ],
  [
    'a repeated entry is listed twice',
    buildZip([entry, entry]),
    [
      ['a.txt', text],
      ['a.txt', text],
    ],
  ],
  [
    'names with .., a backslash, NUL and an absolute path are names',
    buildZip([
      { ...entry, name: '../a.txt' },
      { ...entry, name: 'b\\c.txt' },
      { ...entry, name: 'd\u0000e' },
      { ...entry, name: '/f' },
    ]),
    [
      ['../a.txt', text],
      ['b\\c.txt', text],
      ['d\u0000e', text],
      ['/f', text],
    ],
  ],
  ['comment of the archive', buildZip([entry], { comment: utf8('comentario') }), [['a.txt', text]]],
  [
    'Zip64 records and fields',
    buildZip([entry, { ...entry, name: 'b.txt', method: STORED }], { zip64: true }),
    [
      ['a.txt', text],
      ['b.txt', text],
    ],
  ],
  [
    'CRC-32 that does not match',
    buildZip([{ ...entry, crc: (crcOf(text) ^ 1) >>> 0 }]),
    [['a.txt', null]],
  ],
  [
    'CRC-32 that does not match, stored',
    buildZip([{ ...entry, method: STORED, crc: (crcOf(text) ^ 1) >>> 0 }]),
    [['a.txt', null]],
  ],
  ['encrypted', buildZip([{ ...entry, flags: 1 }]), [['a.txt', null]]],
  [
    'encrypted in the local header only',
    buildZip([{ ...entry, localFlags: 1 }]),
    [['a.txt', null]],
  ],
  ['patched data (bit 5)', buildZip([{ ...entry, flags: 1 << 5 }]), [['a.txt', null]]],
  ['strong encryption (bit 6)', buildZip([{ ...entry, flags: 1 << 6 }]), [['a.txt', null]]],
  ['Deflate64', buildZip([{ ...entry, method: 9, compressed: deflated }]), [['a.txt', null]]],
  ['BZIP2', buildZip([{ ...entry, method: 12, compressed: deflated }]), [['a.txt', null]]],
  ['method of the local header', buildZip([{ ...entry, localMethod: STORED }]), [['a.txt', null]]],
  [
    'stored with another compressed size',
    buildZip([{ ...entry, method: STORED, csize: text.length - 1 }]),
    [['a.txt', null]],
  ],
  [
    'name of the local header',
    buildZip([{ ...entry, localName: utf8('b.txt') }]),
    [['a.txt', null]],
  ],
  [
    'Info-ZIP Unicode Path field',
    buildZip([{ ...entry, extra: pack('HHB', 0x7075, 1, 1) }]),
    [['a.txt', null]],
  ],
  [
    'other extra fields',
    buildZip([{ ...entry, extra: concatBytes(pack('HH', 0x5455, 5), bytes(1, 0, 0, 0, 0)) }]),
    [['a.txt', text]],
  ],
  [
    'data longer than its size',
    buildZip([{ ...entry, usize: text.length - 1 }]),
    [['a.txt', null]],
  ],
  [
    'data shorter than its size',
    buildZip([{ ...entry, usize: text.length + 1 }]),
    [['a.txt', null]],
  ],
  [
    'Deflate cut',
    buildZip([{ ...entry, compressed: deflated.subarray(0, Math.floor(deflated.length / 2)) }]),
    [['a.txt', null]],
  ],
  ['Deflate damaged', buildZip([{ ...entry, compressed: damaged }]), [['a.txt', null]]],
  // The one case where the page is stricter than the CLI, never laxer: the Compression Streams standard rejects bytes after the end of the Deflate data
  // (Chromium and Node 24 do; Node 22 did not), where .NET and Python stop at its end and read the entry.
  [
    'Deflate with bytes after its end',
    buildZip([{ ...entry, compressed: concatBytes(deflated, utf8('resto')) }]),
    [['a.txt', null]],
  ],
  ['not a ZIP', utf8('PK\u0003\u0004 no es un ZIP'), null],
  ['empty file', new Uint8Array(0), null],
  ['bytes after the end record', concatBytes(one, utf8('x')), null],
  ['bytes before the archive', concatBytes(utf8('x'), one), null],
  ['an entry more than the central directory holds', buildZip([entry], { entriesOnDisk: 2 }), null],
  [
    'an entry less than the central directory holds',
    buildZip([entry, entry], { entriesOnDisk: 1 }),
    null,
  ],
  ['an entry on another disk', buildZip([{ ...entry, disk: 1 }]), null],
  [
    'an extra field cut',
    buildZip([{ ...entry, extra: concatBytes(pack('HH', 0x5455, 9), bytes(1)) }]),
    null,
  ],
  [
    'two Zip64 fields',
    buildZip([{ ...entry, extra: pack('HHQQQ', 1, 24, text.length, deflated.length, 0) }], {
      zip64: true,
    }),
    null,
  ],
  [
    'Zip64 markers without a Zip64 record',
    concatBytes(
      one.subarray(0, one.length - 22),
      pack('IHHHHI', 0x06054b50, 0, 0, 1, 1, 0xffffffff),
      one.subarray(one.length - 6),
    ),
    null,
  ],
];

/** Every entry read to its end, as `jornada-verify` reads it: its bytes, or null when it cannot be read. */
async function readAll(archive: Uint8Array<ArrayBuffer>): Promise<Expected> {
  let zip;
  try {
    zip = await readZip(bytesSource(archive));
  } catch (error) {
    if (error instanceof NotZipError) {
      return null;
    }

    throw error;
  }

  const found: [string, Uint8Array | null][] = [];
  for (const [index, path] of zip.paths.entries()) {
    try {
      found.push([path, await zip.read(index, Infinity)]);
    } catch (error) {
      if (!(error instanceof UnreadableEntryError)) {
        throw error;
      }

      found.push([path, null]);
    }
  }

  return found;
}

describe('the ZIP reader of the page UX-132', () => {
  it('has the 41 cases of the rules of jornada-verify', () => {
    expect(cases).toHaveLength(41);
    expect(new Set(cases.map(([name]) => name)).size).toBe(41);
  });

  it.each(cases)('%s', async (_name, archive, expected) => {
    expect(plainAll(await readAll(archive))).toEqual(plainAll(expected));
  });

  it('inflates a decompression bomb only as far as it is asked', async () => {
    // 64 MiB of zeros declared as such: reading 11 bytes reads a few KiB of the archive, never its whole Deflate.
    const size = 64 * 1024 * 1024;
    const bomb = deflate(new Uint8Array(size));
    expect(bomb.length).toBeGreaterThan(32 * 1024);
    const archive = buildZip([
      { name: 'bomba', data: new Uint8Array(0), compressed: bomb, usize: size, crc: 0 },
    ]);
    const counted = { bytes: 0 };
    const source: ByteSource = {
      size: archive.length,
      read: (offset, length) => {
        counted.bytes += length;
        return Promise.resolve(archive.subarray(offset, offset + length));
      },
    };
    const zip = await readZip(source);
    counted.bytes = 0;
    expect(plain(await zip.read(0, 11))).toEqual(plain(new Uint8Array(11)));
    expect(counted.bytes).toBeLessThanOrEqual(64 * 1024);
  });

  it('checks the end of an entry only when the reading asks past its size', async () => {
    // A CRC-32 that does not match is only seen at the end, as in jornada-verify: a reading of part of the entry gives its bytes.
    const zip = await readZip(
      bytesSource(
        buildZip([
          { ...entry, crc: (crcOf(text) ^ 1) >>> 0 },
          { ...entry, name: 'b.txt', method: STORED, crc: (crcOf(text) ^ 1) >>> 0 },
        ]),
      ),
    );
    expect(plain(await zip.read(0, 5))).toEqual(plain(text.subarray(0, 5)));
    expect(plain(await zip.read(0, text.length))).toEqual(plain(text));
    await expect(zip.read(0, text.length + 1)).rejects.toBeInstanceOf(UnreadableEntryError);
    expect(plain(await zip.read(1, text.length))).toEqual(plain(text));
    await expect(zip.read(1, text.length + 1)).rejects.toBeInstanceOf(UnreadableEntryError);
    expect(plain(await zip.read(0, 0))).toEqual([]);
  });

  it('gives at most the size of an entry, and reads the file the person chose', async () => {
    const archive = buildZip([
      { ...entry, method: DEFLATED },
      { ...entry, name: 'b.txt', method: STORED },
    ]);
    const zip = await readZip(blobSource(new File([archive], 'paquete.zip')));
    expect(zip.paths).toEqual(['a.txt', 'b.txt']);
    expect(plain(await zip.read(0, text.length + 100))).toEqual(plain(text));
    expect(plain(await zip.read(1, text.length + 100))).toEqual(plain(text));
  });

  it('tells a file that cannot be read from an entry that cannot', async () => {
    const archive = buildZip([entry]);
    const failing: ByteSource = {
      size: archive.length,
      // The local header of the entry (30 bytes) is gone after the central directory was read.
      read: (offset, length) =>
        length === 30
          ? Promise.reject(new Error('gone'))
          : Promise.resolve(archive.subarray(offset, offset + length)),
    };
    const zip = await readZip(failing);
    await expect(zip.read(0, Infinity)).rejects.toBeInstanceOf(SourceReadError);

    const shorter: ByteSource = { size: 100, read: () => Promise.resolve(new Uint8Array(3)) };
    await expect(readZip(shorter)).rejects.toBeInstanceOf(SourceReadError);
  });

  it('computes the CRC-32 of ZIP', () => {
    expect(crc32(new Uint8Array(0))).toBe(0);
    expect(crc32(utf8('123456789'))).toBe(0xcbf43926);
    expect(crc32(text)).toBe(crcOf(text));
  });
});

import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { STORED, UTF8_FLAG, buildZip, crcOf, utf8, type ZipEntrySpec } from '../../test/zipBuilder';
import {
  FINDING_CODES,
  MAX_ENTRY_BYTES,
  checkPackage,
  foldCase,
  readManifest,
  sha256Hex,
  type Finding,
} from './packageCheck';
import { bytesSource, readZip, type ZipPackage } from './zip';

// The comparison of the page UX-132 against the reports of jornada-verify on the golden vectors (BLK-F1-031 part 31f): the same files flagged, with the
// same codes, for every code the page gives. The vectors are those of the CLI and the Python verifier (tests/Jornada.Verifier.Tests/vectors/verify-v1).

const VECTORS = resolve(process.cwd(), '../../tests/Jornada.Verifier.Tests/vectors/verify-v1');

interface ReportFinding {
  code: string;
  path: string;
}

interface Report {
  steps: { step: number; reason: string | null; findings: ReportFinding[] }[];
}

interface Expected {
  exitCode: number;
  report: string;
}

interface PackageCase {
  name: string;
  package: string;
  remove: string[];
  add: [string, string][];
  replace: [string, string][];
  flip: [string, number][];
  expected: Expected;
}

interface VerifyCase {
  name: string;
  remove: string[];
  add: [string, string][];
  replace: [string, string][];
  unreadable: string[];
  maxEntryBytes: number | null;
  expected: Expected;
}

const packages = JSON.parse(readFileSync(resolve(VECTORS, 'packages.json'), 'utf8')) as {
  packages: { name: string; path: string; sha256: string }[];
  cases: PackageCase[];
};
const vectors = JSON.parse(readFileSync(resolve(VECTORS, 'verify.json'), 'utf8')) as {
  package: [string, string][];
  cases: VerifyCase[];
};

const base64url = (text: string) => new Uint8Array(Buffer.from(text, 'base64url'));

/** The name of an entry, with the UTF-8 flag when it is not ASCII. */
const named = (path: string): Pick<ZipEntrySpec, 'name' | 'flags'> =>
  Buffer.byteLength(path, 'utf8') === path.length
    ? { name: utf8(path) }
    : { name: utf8(path), flags: UTF8_FLAG };
const plain = (value: Uint8Array) => [...value];

/** The codes both give; `TooLarge` is not compared, since the page holds each file whole and the CLI hashes it as it reads it. */
const PARITY_CODES = new Set<string>(FINDING_CODES.filter((code) => code !== 'TooLarge'));

/** The manifest-level codes of the CLI: with one of them the CLI compares no file, and the page reads only `v` and `files` of the manifest. */
const MANIFEST_CODES = new Set([
  'ManifestNotCanonical',
  'ManifestMalformed',
  'ManifestNotSorted',
  'ManifestInconsistent',
]);

/** What jornada-verify says of a package that the page also says: the findings of steps 1 and 2 with a code of the page, without repeats. */
function cliFindings(expected: Expected): Finding[] {
  const report = JSON.parse(expected.report) as Report;
  const found = report.steps
    .filter((step) => step.step === 1 || step.step === 2)
    .flatMap((step) => step.findings)
    .filter((finding) => PARITY_CODES.has(finding.code));
  return [
    ...new Map(found.map((finding) => [`${finding.code} ${finding.path}`, finding])).values(),
  ].map(({ code, path }) => ({ code, path }) as Finding);
}

/** Whether the CLI did not read the manifest as one of version 1 (so it compared no file). */
function cliSkippedFiles(expected: Expected): boolean {
  const report = JSON.parse(expected.report) as Report;
  const files = report.steps.find((step) => step.step === 1);
  return (
    files?.reason === 'unsupportedVersion' ||
    (files?.findings.some((finding) => MANIFEST_CODES.has(finding.code)) ?? false)
  );
}

async function pageFindings(zip: ZipPackage): Promise<Finding[]> {
  const check = await checkPackage(zip);
  return check.findings.filter((finding) => PARITY_CODES.has(finding.code));
}

const sorted = (findings: readonly Finding[]) =>
  [...findings].sort((left, right) =>
    left.path < right.path
      ? -1
      : left.path > right.path
        ? 1
        : FINDING_CODES.indexOf(left.code) - FINDING_CODES.indexOf(right.code),
  );

/** The entries of a golden ZIP, read with the reader of the page. */
async function entriesOf(archive: Uint8Array<ArrayBuffer>): Promise<[string, Uint8Array][]> {
  const zip = await readZip(bytesSource(archive));
  const entries: [string, Uint8Array][] = [];
  for (const [index, path] of zip.paths.entries()) {
    entries.push([path, await zip.read(index, Infinity)]);
  }

  return entries;
}

const goldenZips = new Map(
  packages.packages.map((golden) => [
    golden.name,
    new Uint8Array(readFileSync(resolve(VECTORS, golden.path))),
  ]),
);

describe('the comparison of the page with the golden packages of the real writer (packages.json)', () => {
  it('reads each golden ZIP, whose SHA-256 is the one of its vector', async () => {
    expect(goldenZips.size).toBe(3);
    for (const golden of packages.packages) {
      const archive = goldenZips.get(golden.name);
      expect(archive).toBeDefined();
      if (archive !== undefined) {
        expect(await sha256Hex(archive)).toBe(golden.sha256);
      }
    }
  });

  it.each(packages.cases.map((golden) => [golden.name, golden] as const))(
    '%s',
    async (_name, golden) => {
      const archive = goldenZips.get(golden.package);
      if (archive === undefined) {
        throw new Error(`No golden package ${golden.package}.`);
      }

      const removed = new Set(golden.remove);
      const replaced = new Map(golden.replace.map(([path, content]) => [path, base64url(content)]));
      let entries: [string, Uint8Array][] = (await entriesOf(archive))
        .filter(([path]) => !removed.has(path))
        .map(([path, content]) => [path, replaced.get(path) ?? content]);
      entries = [
        ...entries,
        ...golden.add.map(([path, content]): [string, Uint8Array] => [path, base64url(content)]),
      ];
      for (const [path, offset] of golden.flip) {
        entries = entries.map(([entry, content]) => {
          if (entry !== path) {
            return [entry, content];
          }

          const flipped = new Uint8Array(content);
          flipped[offset] = (flipped[offset] ?? 0) ^ 0x01;
          return [entry, flipped];
        });
      }

      const unchanged =
        golden.remove.length + golden.add.length + golden.replace.length + golden.flip.length === 0;
      const zip = await readZip(
        bytesSource(
          unchanged
            ? archive
            : buildZip(entries.map(([path, content]) => ({ ...named(path), data: content }))),
        ),
      );
      expect(sorted(await pageFindings(zip))).toEqual(sorted(cliFindings(golden.expected)));
    },
  );

  it('has 6 cases with a finding the page also gives', () => {
    expect(packages.cases).toHaveLength(21);
    expect(packages.cases.filter((golden) => cliFindings(golden.expected).length > 0)).toHaveLength(
      6,
    );
  });

  it('names datos/marcajes.csv, and only it, when one of its bytes changed (TST-045)', () => {
    const tst045 = packages.cases.filter((golden) => golden.name.includes('(TST-045)'));
    expect(tst045).toHaveLength(3);
    for (const golden of tst045) {
      expect(cliFindings(golden.expected)).toEqual([
        { code: 'Sha256Mismatch', path: 'datos/marcajes.csv' },
      ]);
    }
  });
});

describe('the comparison of the page with the cases of verify.json', () => {
  const comparable = vectors.cases.filter(
    (found) => found.maxEntryBytes === null && !cliSkippedFiles(found.expected),
  );

  const skipped = vectors.cases.filter(
    (found) => found.maxEntryBytes === null && cliSkippedFiles(found.expected),
  );

  it('compares every case where the CLI read the manifest and no limit of memory applies', () => {
    // 95 cases: 3 with a limit of memory (TooLarge, whose meaning differs) and 6 where the CLI did not read the manifest as one of version 1.
    expect(vectors.cases).toHaveLength(95);
    expect(comparable).toHaveLength(86);
    expect(skipped).toHaveLength(6);
    // 26 of them with a finding the page also gives: every code of the page but ManifestMalformed, which the CLI only gives where it skips the files.
    expect(comparable.filter((found) => cliFindings(found.expected).length > 0)).toHaveLength(26);
    expect(
      new Set(
        comparable.flatMap((found) => cliFindings(found.expected).map((finding) => finding.code)),
      ),
    ).toEqual(new Set([...PARITY_CODES].filter((code) => code !== 'ManifestMalformed')));
  });

  it.each(comparable.map((found) => [found.name, found] as const))('%s', async (_name, found) => {
    const zip = await readZip(bytesSource(zipOf(found)));
    expect(sorted(await pageFindings(zip))).toEqual(sorted(cliFindings(found.expected)));
  });

  it.each(skipped.map((found) => [found.name, found] as const))(
    '%s: the page, which reads only v and files of the manifest, flags no file',
    async (_name, found) => {
      const check = await checkPackage(await readZip(bytesSource(zipOf(found))));
      expect(check.findings.filter((finding) => finding.code !== 'ManifestMalformed')).toEqual([]);
    },
  );
});

/** The ZIP of a case of verify.json: its entries in their order, with the UTF-8 flag on a name that is not ASCII, as the writer and zipfile do. */
function zipOf(found: VerifyCase): Uint8Array<ArrayBuffer> {
  const removed = new Set(found.remove);
  const replaced = new Map(found.replace.map(([path, content]) => [path, content]));
  const entries: [string, string][] = [
    ...vectors.package
      .filter(([path]) => !removed.has(path))
      .map(([path, content]): [string, string] => [path, replaced.get(path) ?? content]),
    ...found.add,
  ];
  const unreadable = new Set(found.unreadable);
  // An entry the CLI cannot open is, in a ZIP, one whose CRC-32 does not match: the page cannot read it to its end.
  const specs: ZipEntrySpec[] = entries.map(([path, content]) => {
    const data = base64url(content);
    return unreadable.has(path)
      ? { ...named(path), data, crc: (crcOf(data) ^ 1) >>> 0 }
      : { ...named(path), data };
  });
  return buildZip(specs);
}

describe('the comparison of the page', () => {
  const manifestOf = (files: { path: string; content: Uint8Array }[], extra: object = {}) =>
    Promise.all(
      files.map(async ({ path, content }) => ({
        bytes: content.length,
        path,
        rows: null,
        sha256: await sha256Hex(new Uint8Array(content)),
      })),
    ).then((listed) => utf8(JSON.stringify({ v: 1, ...extra, files: listed })));

  it('reads a manifest of version 1 by its files, and nothing else of it', () => {
    expect(readManifest(utf8('{"v":1,"files":[]}'))).toEqual({ kind: 'v1', files: [] });
    expect(readManifest(utf8('{"v":2,"files":[]}'))).toEqual({ kind: 'otherVersion' });
    for (const malformed of [
      '',
      'null',
      '[]',
      '{"files":[]}',
      '{"v":"1","files":[]}',
      '{"v":1}',
      '{"v":1,"files":[{"path":"a","sha256":"00","bytes":1}]}',
      `{"v":1,"files":[{"path":"a","sha256":"${'A'.repeat(64)}","bytes":1}]}`,
      `{"v":1,"files":[{"path":"a","sha256":"${'0'.repeat(64)}","bytes":-1}]}`,
      `{"v":1,"files":[{"path":"a","sha256":"${'0'.repeat(64)}","bytes":1.5}]}`,
      `{"v":1,"files":[{"path":"","sha256":"${'0'.repeat(64)}","bytes":1}]}`,
      `{"v":1,"files":[{"path":"a","sha256":"${'0'.repeat(64)}","bytes":1},{"path":"a","sha256":"${'0'.repeat(64)}","bytes":1}]}`,
    ]) {
      expect(readManifest(utf8(malformed))).toEqual({ kind: 'malformed' });
    }

    // Not UTF-8.
    expect(readManifest(new Uint8Array([0x7b, 0xff, 0x7d]))).toEqual({ kind: 'malformed' });
  });

  it('folds only ASCII letters, as PackageV1.FoldCase', () => {
    expect(foldCase('Datos/AÑO.csv')).toBe('datos/aÑo.csv');
  });

  it('gives the manifest and its signature of a package whose files match, and counts them', async () => {
    const file = { path: 'datos/marcajes.csv', content: utf8('folio,tipo\r\n') };
    const manifest = await manifestOf([file]);
    const signature = utf8('eyJhbGciOiJFUzI1NiJ9..firma');
    const check = await checkPackage(
      await readZip(
        bytesSource(
          buildZip([
            { name: file.path, data: file.content },
            { name: 'manifest.json', data: manifest, method: STORED },
            { name: 'manifest.jws', data: signature },
          ]),
        ),
      ),
    );
    expect(check.findings).toEqual([]);
    expect(check.matched).toBe(1);
    expect(check.listed).toBe(1);
    expect(check.otherVersion).toBe(false);
    expect(check.manifest === null ? null : plain(check.manifest)).toEqual(plain(manifest));
    expect(check.signature === null ? null : plain(check.signature)).toEqual(plain(signature));
  });

  it('does not read a file the manifest lists larger than it holds in memory (TooLarge)', async () => {
    const reads: number[] = [];
    const archive = buildZip([
      { name: 'grande.bin', data: utf8('x') },
      {
        name: 'manifest.json',
        data: utf8(
          JSON.stringify({
            v: 1,
            files: [{ path: 'grande.bin', sha256: '0'.repeat(64), bytes: MAX_ENTRY_BYTES + 1 }],
          }),
        ),
      },
      { name: 'manifest.jws', data: utf8('firma') },
    ]);
    const zip = await readZip(bytesSource(archive));
    const counting: ZipPackage = {
      paths: zip.paths,
      read: (index, limit) => {
        reads.push(index);
        return zip.read(index, limit);
      },
    };
    const check = await checkPackage(counting);
    expect(check.findings).toEqual([{ code: 'TooLarge', path: 'grande.bin' }]);
    expect(reads).not.toContain(0);
  });

  it('does not compare the files of a manifest of another version, nor of one it cannot read', async () => {
    const otherVersion = await checkPackage(
      await readZip(
        bytesSource(
          buildZip([
            { name: 'a.txt', data: utf8('a') },
            { name: 'manifest.json', data: utf8('{"v":2,"files":[]}') },
            { name: 'manifest.jws', data: utf8('firma') },
          ]),
        ),
      ),
    );
    expect(otherVersion.otherVersion).toBe(true);
    expect(otherVersion.findings).toEqual([]);

    const malformed = await checkPackage(
      await readZip(
        bytesSource(
          buildZip([
            { name: 'a.txt', data: utf8('a') },
            { name: 'manifest.json', data: utf8('no es JSON') },
          ]),
        ),
      ),
    );
    expect(malformed.findings).toEqual([
      { code: 'ManifestMalformed', path: 'manifest.json' },
      { code: 'MissingSignature', path: 'manifest.jws' },
    ]);
  });
});

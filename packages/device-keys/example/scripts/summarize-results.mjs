// Summarizes the results file that the harness exports ("Copiar resultados" / "Compartir resultados") into the rows of
// the ADR-021 tables of docs/development/blk-f0-002-guia-de-dispositivos.md. The signatures themselves are verified by
// `dotnet test` and the Vitest suite with the exported vector file (section 7 of the guide), never by this script.
//
//   node packages/device-keys/example/scripts/summarize-results.mjs <results.json>
//
// Exit code 0: the results file was read and summarized. 1: unreadable input or not a results file. Messages are in
// Spanish (they go to the owner); code and comments are in English. Only the Node standard library is used; nothing is
// written and nothing leaves the machine.
import { readFileSync } from 'node:fs';

const FORMAT = 'jornada-device-spike-results/v1';

function readJson(path) {
  try {
    return JSON.parse(readFileSync(path, 'utf8'));
  } catch (error) {
    console.error(`No se pudo leer ${path}: ${error.message}`);
    process.exit(1);
  }
}

function cell(value) {
  return value === undefined || value === null || value === ''
    ? '?'
    : String(value).replaceAll('|', '/');
}

const [resultsPath] = process.argv.slice(2);
if (resultsPath === undefined) {
  console.error('Uso: node summarize-results.mjs <results.json>');
  process.exit(1);
}
const results = readJson(resultsPath);
if (results.format !== FORMAT) {
  console.error(
    `${resultsPath} no es un archivo de resultados del arnés (format esperado: ${FORMAT}).`,
  );
  process.exit(1);
}
const tests = results.tests ?? {};
const phone = results.phone ?? {};

console.log(
  `Teléfono: ${cell(phone.model)} | ${cell(phone.osVersion)} | app ${cell(phone.appVersion)}\n`,
);
for (const id of ['t1', 't1b', 't2', 't3', 't4', 't5a', 't5b', 't5c']) {
  const entry = tests[id];
  console.log(
    `${id}: ${entry === undefined ? 'sin ejecutar' : `${entry.status} - ${entry.summary}`}`,
  );
}

const t1 = tests.t1?.data ?? {};
const t2 = tests.t2?.data ?? {};
const t3 = tests.t3?.data ?? {};
const t4 = tests.t4?.data ?? {};

const comparisons = Array.isArray(t3.comparisons) ? t3.comparisons : [];
const twoHours = comparisons.find((item) => item.verdict === 'pass');
const lastComparison = comparisons.at(-1);
const delta = twoHours ?? lastComparison;
const t4Ok =
  t4.cipherVersion !== undefined &&
  t4.file?.plainSqliteHeader === false &&
  t4.file?.plaintextMarkerFound === false &&
  t4.openWithoutKey?.readable === false &&
  t4.openWithWrongKey?.readable === false &&
  t4.openWithRightKey?.readable === true;

console.log('\nFila para la tabla A (llaves y firma):\n');
console.log(
  `| ${cell(phone.model)} | ${cell(phone.osVersion)} | ${cell(t1.default?.keyStorageLevel)} | ${cell(t1.withoutStrongBox?.keyStorageLevel)} | ` +
    `${cell(t1.default?.generateKeyMs)} | ${cell(t2.signLatencyMs?.p50Ms)} / ${cell(t2.signLatencyMs?.p95Ms)} | ` +
    `${cell(t1.requireHardware?.outcome)}${t1.requireHardware?.code ? ` (${t1.requireHardware.code})` : ''} | ` +
    `PENDIENTE: dotnet test | |`,
);
console.log('\nFila para la tabla B (reloj, SQLCipher y atestación):\n');
console.log(
  `| ${cell(phone.model)} | ` +
    `${delta === undefined ? 'sin comparar' : `${cell(delta.elapsedWallMinutes)} min: ${cell(delta.differenceMs)} ms (${cell(delta.verdict)})`} | ` +
    `${t3.rebootDetectedEver === true ? 'sí' : 'no / sin probar'} | ` +
    `${t4.cipherVersion === undefined ? 'sin ejecutar' : `${t4Ok ? 'cifra' : 'FALLA'} (SQLCipher ${cell(t4.cipherVersion)})`} | ` +
    `${cell(tests.t5a?.summary ?? tests.t5c?.summary)} | ${cell(tests.t5b?.summary)} | |`,
);

process.exit(0);

// The bundle of the app in CI (`pnpm --filter @jornada/mobile check:bundle`): Metro bundles the Android JavaScript as EAS would (`expo export`, no
// native build), which fails on any import it cannot resolve, and the source map must show one copy of each package with module state
// (singletons.js): two copies of React would break every hook of @jornada/api-client at run time.
import { execFileSync } from 'node:child_process';
import { readdirSync, readFileSync, rmSync } from 'node:fs';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const { SINGLETONS } = require('../singletons.js') as { SINGLETONS: string[] };
const app = fileURLToPath(new URL('..', import.meta.url));
const output = join(app, 'dist');

rmSync(output, { recursive: true, force: true });
execFileSync(
  process.execPath,
  [
    require.resolve('expo/bin/cli'),
    'export',
    '--platform',
    'android',
    '--output-dir',
    output,
    '--dump-sourcemap',
  ],
  { cwd: app, stdio: ['ignore', 'ignore', 'inherit'], env: { ...process.env, CI: '1' } },
);

const bundles = join(output, '_expo', 'static', 'js', 'android');
const map = readdirSync(bundles).find((file) => file.endsWith('.map'));
if (map === undefined) {
  process.stderr.write('✗ expo export left no source map\n');
  process.exit(1);
}

const { sources } = JSON.parse(readFileSync(join(bundles, map), 'utf8')) as { sources: string[] };
const failures: string[] = [];
for (const name of SINGLETONS) {
  // Each copy lives in its own directory of the pnpm store: …/node_modules/.pnpm/<name@version_peers>/node_modules/<name>/…
  const marker = `/node_modules/${name}/`;
  const copies = new Set(
    sources
      .filter((source) => source.includes(marker))
      .map((source) => source.slice(0, source.indexOf(marker))),
  );
  if (copies.size !== 1) {
    failures.push(
      `${name}: ${String(copies.size)} copies in the bundle (${[...copies].join(', ')})`,
    );
  }
}

if (failures.length > 0) {
  for (const failure of failures) {
    process.stderr.write(`✗ ${failure}\n`);
  }

  process.exit(1);
}

process.stdout.write(
  `OK: the Android bundle resolves, with one copy of ${SINGLETONS.join(', ')}.\n`,
);

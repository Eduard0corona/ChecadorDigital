// TST-077 in CI (`pnpm --filter @jornada/mobile check:permissions`): resolves the native configuration of the release variant with every config
// plugin (`expo config --type introspect`, nothing is written) and fails if it declares a permission the app may not have, allows the backup, or
// loads anything over cleartext. The rules are in ./permissions.ts, with their tests.
import { execFileSync } from 'node:child_process';
import { createRequire } from 'node:module';
import {
  permissionViolations,
  releaseTransportViolations,
  type IntrospectedConfig,
} from './permissions.ts';

// The CLI of Expo with this same Node, without a package manager in between: its notices (an engine warning, for one) would go to the
// standard output and break the JSON.
const expoCli = createRequire(import.meta.url).resolve('expo/bin/cli');
const output = execFileSync(
  process.execPath,
  [expoCli, 'config', '--type', 'introspect', '--json'],
  {
    cwd: new URL('..', import.meta.url),
    env: { ...process.env, APP_VARIANT: 'production' },
    encoding: 'utf8',
    maxBuffer: 64 * 1024 * 1024,
  },
);
const config = JSON.parse(output) as IntrospectedConfig;
const violations = [...permissionViolations(config), ...releaseTransportViolations(config)];
if (violations.length > 0) {
  for (const violation of violations) {
    process.stderr.write(`✗ ${violation}\n`);
  }

  process.exit(1);
}

process.stdout.write(
  'OK: TST-077, the release variant declares no forbidden permission, no backup and no cleartext traffic.\n',
);

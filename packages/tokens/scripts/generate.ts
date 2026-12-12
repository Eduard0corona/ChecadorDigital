// Regenerates generated/ from tokens.json (09 §2.2-§2.3): `pnpm --filter @jornada/tokens generate`. Runs on Node 24 with
// type stripping; the test "the generated files are up to date" fails when someone edits tokens.json and forgets this.
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { renderPaperTheme, renderTailwindCss, type Tokens } from '../src/render.ts';

const root = fileURLToPath(new URL('..', import.meta.url));
const tokens = JSON.parse(readFileSync(`${root}tokens.json`, 'utf8')) as Tokens;
writeFileSync(`${root}generated/tailwind.css`, renderTailwindCss(tokens));
writeFileSync(`${root}generated/paperTheme.ts`, renderPaperTheme(tokens));

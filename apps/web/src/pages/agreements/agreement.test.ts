import type { AgreementSummary } from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import {
  appendBlock,
  applyFormat,
  insertAt,
  sectionHeading,
  shortSha,
  skeletonOf,
  stateOf,
  variableProblems,
  variablesIn,
} from './agreement';
import { parseInline, parseMarkdown } from './markdown';

const summary = (overrides: Partial<AgreementSummary> = {}): AgreementSummary => ({
  id: 'a1',
  employerId: 'e1',
  title: 'Convenio',
  hasDraft: false,
  versionInForce: null,
  ...overrides,
});

const inForce = {
  id: 'v1',
  versionNumber: 1,
  status: 'Published',
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  publishedByUserId: 'u',
  contentSha256: '0'.repeat(64),
};

describe('the state of the agreement of an employer', () => {
  it('tells apart no agreement, no version, a draft, a version in force and one with changes to publish', () => {
    expect(stateOf(undefined)).toBe('missing');
    expect(stateOf(summary())).toBe('noVersion');
    expect(stateOf(summary({ hasDraft: true }))).toBe('draft');
    expect(stateOf(summary({ versionInForce: inForce }))).toBe('inForce');
    expect(stateOf(summary({ versionInForce: inForce, hasDraft: true }))).toBe('inForceWithDraft');
  });

  it('shows the first 12 digits of a hash', () => {
    expect(shortSha('a3f1c9e2b4d6ffffffff')).toBe('a3f1c9e2b4d6');
  });
});

describe('the variables of a draft (as the API reads them)', () => {
  const variables = [
    { key: 'razon_social', available: true },
    { key: 'uso_de_foto', available: false },
  ];

  it('finds each variable once, in order, and only lower case words joined by _', () => {
    expect(
      variablesIn(
        '{razon_social} y {uso_de_foto}, otra vez {razon_social}; {Mayus} {a__b} {#clave}',
      ),
    ).toEqual(['razon_social', 'uso_de_foto']);
  });

  it('tells apart the ones the agreement does not have from the ones it cannot fill yet', () => {
    expect(variableProblems('{razon_social} {uso_de_foto} {inventada}', variables)).toEqual({
      unknown: ['inventada'],
      unavailable: ['uso_de_foto'],
    });
  });
});

describe('the editing of the draft', () => {
  const section = { key: 'medio-electronico', name: 'Medio electrónico' };

  it('writes the heading of a section with the anchor the API detects', () => {
    expect(sectionHeading(section)).toBe('## Medio electrónico {#medio-electronico}');
  });

  it('starts a draft with the headings alone, never with text that would count as the section', () => {
    const text = skeletonOf([section, { key: 'conservacion', name: 'Conservación' }]);

    expect(text).toBe(
      '## Medio electrónico {#medio-electronico}\n\n\n## Conservación {#conservacion}\n\n',
    );
    expect(parseMarkdown(text).every((block) => block.kind === 'heading')).toBe(true);
  });

  it('inserts at the cursor, or in place of the selection, and leaves the cursor after it', () => {
    expect(insertAt('Hola  mundo', 5, 5, '{razon_social}')).toEqual({
      text: 'Hola {razon_social} mundo',
      selectionStart: 19,
      selectionEnd: 19,
    });
    expect(insertAt('Hola XX mundo', 5, 7, 'a').text).toBe('Hola a mundo');
  });

  it('adds a block at the end after an empty line', () => {
    expect(appendBlock('Texto\n\n\n', '## Otra {#otra}').text).toBe('Texto\n\n## Otra {#otra}\n\n');
    expect(appendBlock('', '## Otra {#otra}').text).toBe('## Otra {#otra}\n\n');
  });

  it('wraps the selection in bold, and starts a heading or an item on the line of the cursor', () => {
    expect(applyFormat('Hola mundo', 5, 10, 'bold')).toEqual({
      text: 'Hola **mundo**',
      selectionStart: 7,
      selectionEnd: 12,
    });
    expect(applyFormat('Hola', 2, 2, 'bold')).toEqual({
      text: 'Ho****la',
      selectionStart: 4,
      selectionEnd: 4,
    });
    expect(applyFormat('Uno\n', 4, 4, 'list').text).toBe('Uno\n- ');
    expect(applyFormat('Uno', 3, 3, 'heading').text).toBe('Uno\n## ');
  });
});

describe('the Markdown of the preview', () => {
  it('reads headings without their anchor, paragraphs, lists, bold and variables', () => {
    expect(
      parseMarkdown(
        [
          '## Medio electrónico {#medio-electronico}',
          'La app de {razon_social}',
          'registra **todo**.',
          '',
          '- Entrada',
          '- Salida',
          '  con su hora',
          '1. Primero',
          '```',
          '**sin formato**',
          '```',
        ].join('\r\n'),
      ),
    ).toEqual([
      { kind: 'heading', level: 2, content: [{ kind: 'text', text: 'Medio electrónico' }] },
      {
        kind: 'paragraph',
        content: [
          { kind: 'text', text: 'La app de ' },
          { kind: 'variable', name: 'razon_social' },
          { kind: 'text', text: ' registra ' },
          { kind: 'bold', children: [{ kind: 'text', text: 'todo' }] },
          { kind: 'text', text: '.' },
        ],
      },
      {
        kind: 'list',
        ordered: false,
        items: [
          [{ kind: 'text', text: 'Entrada' }],
          [{ kind: 'text', text: 'Salida con su hora' }],
        ],
      },
      { kind: 'list', ordered: true, start: 1, items: [[{ kind: 'text', text: 'Primero' }]] },
      { kind: 'code', text: '**sin formato**' },
    ]);
  });

  it('keeps the numbers of the clauses: items apart are one list, and a list after a paragraph starts at its own number', () => {
    const text = (value: string) => [{ kind: 'text', text: value }];
    expect(
      parseMarkdown(
        [
          '1. Objeto del contrato.',
          '',
          '2. Obligaciones del encargado.',
          '   y de sus empleados.',
          '',
          '3) Confidencialidad.',
          '',
          'Conforme a la cláusula 3:',
          '',
          '5. Vigencia.',
          '- Una viñeta',
        ].join('\n'),
      ),
    ).toEqual([
      {
        kind: 'list',
        ordered: true,
        start: 1,
        items: [
          text('Objeto del contrato.'),
          text('Obligaciones del encargado. y de sus empleados.'),
          text('Confidencialidad.'),
        ],
      },
      { kind: 'paragraph', content: text('Conforme a la cláusula 3:') },
      { kind: 'list', ordered: true, start: 5, items: [text('Vigencia.')] },
      { kind: 'list', ordered: false, items: [text('Una viñeta')] },
    ]);
  });

  it('leaves as text what is not bold or a variable', () => {
    expect(parseInline('** suelto** {Mayus} 2 * 3')).toEqual([
      { kind: 'text', text: '** suelto** {Mayus} 2 * 3' },
    ]);
  });
});

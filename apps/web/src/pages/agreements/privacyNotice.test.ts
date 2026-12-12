import type {
  PrivacyNoticeSummary,
  PrivacyNoticeVersionSummary,
  PrivacyNoticeView,
} from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import {
  NEW_PRIVACY_NOTICE,
  PRIVACY_NOTICES,
  contactValue,
  draftValue,
  draftsOf,
  inForceOf,
  nextNumberOf,
  noticeStateOf,
  privacyNoticePath,
  privacyNoticeVersionPath,
  publicationBlock,
} from './privacyNotice';

const version = (
  kind: string,
  number: number,
  overrides: Partial<PrivacyNoticeVersionSummary> = {},
): PrivacyNoticeVersionSummary => ({
  id: `${kind}-${String(number)}`,
  kind,
  versionNumber: number,
  status: 'Published',
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  publishedByUserId: 'u',
  contentSha256: '0'.repeat(64),
  ...overrides,
});

const summary = (overrides: Partial<PrivacyNoticeSummary> = {}): PrivacyNoticeSummary => ({
  id: 'p1',
  employerId: 'e1',
  hasDataContact: true,
  hasFullDraft: false,
  hasSimplifiedDraft: false,
  fullInForce: null,
  simplifiedInForce: null,
  ...overrides,
});

const SECTIONS = ['responsable', 'finalidades'].map((key) => ({ key, name: key, present: true }));

const notice = (overrides: Partial<PrivacyNoticeView> = {}): PrivacyNoticeView => ({
  id: 'p1',
  employerId: 'e1',
  dataContact: 'Departamento de Datos Personales',
  fullDraftMarkdown: '## Responsable {#responsable}\n{razon_social}',
  fullDraftSha256: '1'.repeat(64),
  fullDraftSections: SECTIONS,
  simplifiedDraftMarkdown: '{razon_social} y {contacto_de_datos}',
  simplifiedDraftSha256: '2'.repeat(64),
  variables: [
    { key: 'razon_social', description: 'Nombre de la razón social', available: true },
    { key: 'contacto_de_datos', description: 'Contacto', available: true },
    { key: 'subencargados', description: 'Subencargados', available: false },
  ],
  versions: [],
  etag: '"1"',
  ...overrides,
});

describe('the privacy notice of an employer in the list', () => {
  it('RF_ADM_014_tells_apart_no_notice_a_missing_contact_nothing_in_force_one_kind_in_force_and_both', () => {
    expect(noticeStateOf(undefined)).toBe('missing');
    // The contact goes first: without it nothing is published (PRV-036), whatever is in force.
    expect(noticeStateOf(summary({ hasDataContact: false, fullInForce: version('Full', 1) }))).toBe(
      'noContact',
    );
    expect(noticeStateOf(summary())).toBe('noVersion');
    expect(noticeStateOf(summary({ fullInForce: version('Full', 1) }))).toBe('onlyFull');
    expect(noticeStateOf(summary({ simplifiedInForce: version('Simplified', 1) }))).toBe(
      'onlySimplified',
    );
    expect(
      noticeStateOf(
        summary({ fullInForce: version('Full', 2), simplifiedInForce: version('Simplified', 1) }),
      ),
    ).toBe('inForce');
  });

  it('names the drafts it has to publish', () => {
    expect(draftsOf(undefined)).toBe('none');
    expect(draftsOf(summary())).toBe('none');
    expect(draftsOf(summary({ hasFullDraft: true }))).toBe('full');
    expect(draftsOf(summary({ hasSimplifiedDraft: true }))).toBe('simplified');
    expect(draftsOf(summary({ hasFullDraft: true, hasSimplifiedDraft: true }))).toBe('both');
  });

  it('puts only opaque ids in its paths', () => {
    expect(PRIVACY_NOTICES).toBe('/configuracion/convenio/aviso-de-privacidad');
    expect(NEW_PRIVACY_NOTICE).toBe('/configuracion/convenio/aviso-de-privacidad/nuevo');
    expect(privacyNoticePath('p 1')).toBe('/configuracion/convenio/aviso-de-privacidad/p%201');
    expect(privacyNoticeVersionPath('p1', 'v/1')).toBe(
      '/configuracion/convenio/aviso-de-privacidad/p1/versiones/v%2F1',
    );
  });
});

describe('the versions of each kind', () => {
  it('PRV_007_numbers_the_versions_of_each_kind_on_their_own', () => {
    const versions = [
      version('Simplified', 1),
      version('Full', 2),
      version('Full', 1, { status: 'Superseded' }),
    ];
    expect(nextNumberOf(versions, 'Full')).toBe(3);
    expect(nextNumberOf(versions, 'Simplified')).toBe(2);
    expect(nextNumberOf([], 'Full')).toBe(1);
    expect(inForceOf(versions, 'Full')?.id).toBe('Full-2');
    expect(inForceOf(versions, 'Simplified')?.id).toBe('Simplified-1');
    expect(inForceOf([version('Full', 1, { status: 'Superseded' })], 'Full')).toBeUndefined();
  });
});

describe('what a save sends', () => {
  it('RF_ADM_014_sends_the_contact_trimmed_and_null_for_a_blank_contact_or_draft', () => {
    expect(contactValue('  Área de datos, datos@andina.mx  ')).toBe(
      'Área de datos, datos@andina.mx',
    );
    expect(contactValue('   ')).toBeNull();
    expect(draftValue(' \n ')).toBeNull();
    // A draft is sent as it is written: the API keeps its canonical form.
    expect(draftValue('## Título\n\nTexto  \n')).toBe('## Título\n\nTexto  \n');
  });
});

describe('why a kind cannot be published', () => {
  it('PRV_036_blocks_the_publication_without_the_data_contact_after_unsaved_changes_and_a_missing_draft', () => {
    expect(publicationBlock(notice({ dataContact: null }), 'Simplified', true)).toEqual({
      reason: 'unsaved',
    });
    expect(
      publicationBlock(
        notice({ dataContact: null, simplifiedDraftMarkdown: null }),
        'Simplified',
        false,
      ),
    ).toEqual({ reason: 'noDraft' });
    expect(publicationBlock(notice({ dataContact: null }), 'Simplified', false)).toEqual({
      reason: 'noContact',
    });
    expect(publicationBlock(notice({ dataContact: null }), 'Full', false)).toEqual({
      reason: 'noContact',
    });
    expect(publicationBlock(notice(), 'Simplified', false)).toBeNull();
  });

  it('PRV_004_blocks_the_full_notice_without_every_section_of_art_15_but_never_the_simplified_one', () => {
    const missing = notice({
      fullDraftSections: [
        ...SECTIONS,
        { key: 'transferencias', name: 'Transferencias', present: false },
      ],
    });
    expect(publicationBlock(missing, 'Full', false)).toEqual({ reason: 'sections' });
    expect(publicationBlock(missing, 'Simplified', false)).toBeNull();
    expect(publicationBlock(notice(), 'Full', false)).toBeNull();
  });

  it('blocks a draft that uses a variable that cannot be filled yet, naming it, before the sections', () => {
    expect(
      publicationBlock(
        notice({
          fullDraftMarkdown: 'Encargados: {subencargados}.',
          fullDraftSections: [{ key: 'responsable', name: 'Responsable', present: false }],
        }),
        'Full',
        false,
      ),
    ).toEqual({ reason: 'variables', names: ['subencargados'] });
  });
});

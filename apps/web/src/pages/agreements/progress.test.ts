import { describe, expect, it } from 'vitest';
import {
  acceptedShare,
  isHrChannel,
  isProgressStatus,
  isValidReference,
  progressPath,
  registrableOf,
} from './progress';

const totals = (workers: number | string, accepted: number | string) => ({
  workers,
  accepted,
  withoutAgreement: 0,
  pendingReacceptance: 0,
  declined: 0,
});

describe('the progress of the acceptance', () => {
  it('lives under the agreement, by its opaque id', () => {
    expect(progressPath('a1')).toBe('/configuracion/convenio/a1/avance');
    expect(progressPath('a/1')).toBe('/configuracion/convenio/a%2F1/avance');
  });

  it('RF_ADM_013_CA1_counts_as_accepted_only_whoever_has_nothing_pending_rounded_down', () => {
    expect(acceptedShare(totals(4, 1))).toBe(0.25);
    // 2 of 3 is 66.6 %: never shown as 67 %, and 199 of 200 never as 100 %.
    expect(acceptedShare(totals(3, 2))).toBe(0.66);
    expect(acceptedShare(totals(200, 199))).toBe(0.99);
    expect(acceptedShare(totals('4', '4'))).toBe(1);
    expect(acceptedShare(totals(0, 0))).toBeNull();
  });

  it('RN_189_offers_a_registration_only_of_the_version_pending_when_it_is_the_one_in_force', () => {
    expect(registrableOf({ pendingVersionNumber: 2 }, { versionNumber: 2 })).toBe('record');
    expect(registrableOf({ pendingVersionNumber: '2' }, { versionNumber: 2 })).toBe('record');
    expect(registrableOf({ pendingVersionNumber: null }, { versionNumber: 2 })).toBe('nothing');
    expect(registrableOf({ pendingVersionNumber: 2 }, null)).toBe('nothing');
    // The projection follows a publication a moment later: the row still names the version before it.
    expect(registrableOf({ pendingVersionNumber: 2 }, { versionNumber: 3 })).toBe('updating');
  });

  it('knows the standings of RN-168 and the channels of HR, written exactly as the API names them', () => {
    expect(isProgressStatus('PendingReacceptance')).toBe(true);
    expect(isProgressStatus('pendingreacceptance')).toBe(false);
    expect(isHrChannel('Paper')).toBe(true);
    expect(isHrChannel('Cct')).toBe(true);
    expect(isHrChannel('InternalRegulation')).toBe(true);
    // The app and the web portal are of the person.
    expect(isHrChannel('App')).toBe(false);
    expect(isHrChannel('Web')).toBe(false);
  });

  it('RN_189_keeps_a_reference_of_one_line_of_up_to_200_characters_once_trimmed', () => {
    expect(isValidReference('CCT 2026, cláusula 14')).toBe(true);
    expect(isValidReference(`  ${'a'.repeat(200)}  `)).toBe(true);
    expect(isValidReference('a'.repeat(201))).toBe(false);
    expect(isValidReference('   ')).toBe(false);
    expect(isValidReference('Expediente 1043\narchivo de RH')).toBe(false);
    expect(isValidReference('Expediente\t1043')).toBe(false);
    // In NFC an "e" and its combining accent are one character, as the API counts them.
    expect(isValidReference(`${'a'.repeat(199)}é`)).toBe(true);
  });
});

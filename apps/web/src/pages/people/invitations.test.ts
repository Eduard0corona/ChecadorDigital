import { describe, expect, it } from 'vitest';
import type { InvitationView } from '@jornada/api-client';
import { canReprint, chosenWorkersOf, daysWaiting, isInvitationStatus } from './invitations';
import { qrPath } from './QrCode';

/** Whether the module at a row and column (of the symbol, without the quiet zone) is drawn. */
const dark = (path: string, row: number, column: number) =>
  path.includes(`M${String(column + 4)} ${String(row + 4)}h1v1h-1z`);

describe('the QR of a printed invitation', () => {
  it('draws the symbol of the payload inside a quiet zone of four modules, with its three finder patterns', () => {
    const { path, size } = qrPath('JACT1:K7Q2M9XAP0:0042');
    const modules = size - 8;

    // A version of 17 + 4·v modules: the payload of 05 §8.4 fits in a small one.
    expect((modules - 17) % 4).toBe(0);
    expect(modules).toBeGreaterThanOrEqual(21);
    expect(modules).toBeLessThanOrEqual(33);
    // The finder patterns: a dark ring of 7 with a light ring inside and a dark centre of 3, at three corners; the fourth corner has none.
    for (const [row, column] of [
      [0, 0],
      [0, modules - 7],
      [modules - 7, 0],
    ] as const) {
      expect(dark(path, row, column)).toBe(true);
      expect(dark(path, row + 6, column + 6)).toBe(true);
      expect(dark(path, row + 1, column + 1)).toBe(false);
      expect(dark(path, row + 3, column + 3)).toBe(true);
    }

    expect(dark(path, modules - 7, modules - 7) && dark(path, modules - 6, modules - 6)).toBe(
      false,
    );
    // Nothing is drawn in the quiet zone.
    expect(path).not.toMatch(/M[0-3] /);
    expect(path).not.toMatch(/M\d+ [0-3]h/);
  });

  it('is the same for the same payload and different for another', () => {
    expect(qrPath('JACT1:K7Q2M9XAP0:0042')).toEqual(qrPath('JACT1:K7Q2M9XAP0:0042'));
    expect(qrPath('JACT1:K7Q2M9XAP0:0042').path).not.toBe(qrPath('JACT1:K7Q2M9XAP1:0042').path);
  });
});

describe('the workers chosen for the sheets', () => {
  it('are read from the state the list leaves, in its order', () => {
    expect(
      chosenWorkersOf({
        workers: [
          { id: 'emp-b', name: 'Beto' },
          { id: 'emp-a', name: 'Ana' },
        ],
      }),
    ).toEqual([
      { id: 'emp-b', name: 'Beto' },
      { id: 'emp-a', name: 'Ana' },
    ]);
  });

  it.each([
    ['no state', undefined],
    ['a null state', null],
    ['a state of another page', { saved: true }],
    ['no one chosen', { workers: [] }],
    ['a worker without a name', { workers: [{ id: 'emp-a' }] }],
    ['a worker that is not an object', { workers: ['emp-a'] }],
  ])('are none with %s', (_case, state) => {
    expect(chosenWorkersOf(state)).toBeNull();
  });
});

describe('the invitations without activation', () => {
  const sentAt = '2026-12-01T15:00:00Z';
  const invitation = (status: string): InvitationView => ({
    id: 'inv-1',
    employeeId: 'emp-ana',
    displayName: 'Ana López',
    channel: 'Printed',
    status,
    sentAt,
    expiresAt: '2026-12-08T15:00:00Z',
    activatedAt: null,
    reminderCount: 0,
  });

  it.each([
    ['Sent', true],
    ['Expired', true],
    ['Activated', false],
    ['Revoked', false],
    ['Unknown', false],
  ])('an invitation %s can be printed again: %s', (status, expected) => {
    expect(canReprint(invitation(status))).toBe(expected);
  });

  it.each([
    ['2026-12-01T14:00:00Z', 0],
    ['2026-12-02T14:59:59Z', 0],
    ['2026-12-02T15:00:00Z', 1],
    ['2026-12-05T20:00:00Z', 4],
  ])('at %s it has waited %i whole days', (now, days) => {
    expect(daysWaiting(invitation('Sent'), Date.parse(now))).toBe(days);
  });

  it('knows only the statuses of the API', () => {
    expect(['Sent', 'Expired', 'Activated', 'Revoked', 'sent', ''].map(isInvitationStatus)).toEqual(
      [true, true, true, true, false, false],
    );
  });
});

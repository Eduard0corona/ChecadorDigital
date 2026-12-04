import { describe, expect, it } from 'vitest';
import { placeErrors } from './VerificationRuleFormPage';
import { emptyRow, expressionOf, newRule, valuesOf, variantTypes } from './rule';

describe('the rule as the form holds it', () => {
  it('starts a new rule as the rule by default of the platform (02 §4.1)', () => {
    expect(expressionOf(newRule())).toEqual({
      byWorkMode: {
        OnSite: {
          allowedChannels: ['App'],
          default: { allOf: [{ anyOf: ['RotatingQr', 'Geofence'] }] },
        },
        Remote: { allowedChannels: ['App', 'Web'], default: { allOf: [] } },
        Field: { allowedChannels: ['App'], default: { allOf: [{ anyOf: ['FreeLocation'] }] } },
      },
    });
  });

  it('reads a rule of the API and gives it back the same, with its variants by type of punch as they came', () => {
    const expression = {
      byWorkMode: {
        OnSite: {
          allowedChannels: ['Kiosk', 'App'],
          default: { allOf: [{ anyOf: ['RotatingQr'] }, { anyOf: ['SelfieEvidence'] }] },
          ClockIn: { allOf: [{ anyOf: ['Geofence'] }] },
        },
        Remote: { allowedChannels: ['Web'], default: { allOf: [{ anyOf: ['WebIp'] }] } },
        Field: { allowedChannels: ['App'], default: { allOf: [] }, BreakEnd: { allOf: [] } },
      },
    };

    const { values, variants } = valuesOf('Planta', expression);

    expect(values.name).toBe('Planta');
    expect(values.modes.OnSite.channels).toEqual({ App: true, Kiosk: true, Web: false });
    expect(values.modes.OnSite.rows).toEqual([
      { ...emptyRow(), RotatingQr: true },
      { ...emptyRow(), SelfieEvidence: true },
    ]);
    expect(variantTypes(variants, 'OnSite')).toEqual(['ClockIn']);
    expect(variantTypes(variants, 'Remote')).toEqual([]);
    expect(variantTypes(variants, 'Field')).toEqual(['BreakEnd']);
    // The channels go in the order of the form; the API keeps them as a set.
    expect(expressionOf(values, variants)).toEqual({
      byWorkMode: {
        ...expression.byWorkMode,
        OnSite: { ...expression.byWorkMode.OnSite, allowedChannels: ['App', 'Kiosk'] },
      },
    });
  });

  it('reads what is not a rule as empty, so saving it gets the errors of the API instead of breaking the page', () => {
    const { values, variants } = valuesOf('Rara', {
      byWorkMode: { OnSite: 'x', Remote: { default: 3 } },
    });

    expect(values.modes.OnSite).toEqual({
      channels: { App: false, Kiosk: false, Web: false },
      rows: [],
    });
    expect(values.modes.Remote.rows).toEqual([]);
    expect(values.modes.Field.channels).toEqual({ App: false, Kiosk: false, Web: false });
    expect(variantTypes(variants, 'Field')).toEqual([]);
    expect(valuesOf('Nada', null).values.modes.Remote.rows).toEqual([]);
  });

  it('drops a method it does not know, which the form could not show', () => {
    const { values } = valuesOf('Futura', {
      byWorkMode: {
        OnSite: {
          allowedChannels: ['App', 'SupervisorAssisted'],
          default: { allOf: [{ anyOf: ['FaceVerification', 'Geofence'] }] },
        },
      },
    });

    expect(values.modes.OnSite.channels).toEqual({ App: true, Kiosk: false, Web: false });
    expect(values.modes.OnSite.rows).toEqual([{ ...emptyRow(), Geofence: true }]);
  });
});

describe('the errors of the API on the form', () => {
  it('puts each error on the name, on its mode, or under the form', () => {
    expect(
      placeErrors({
        name: ['Ya existe.'],
        'expression.byWorkMode.OnSite.allowedChannels': ['Sin canales.'],
        'expression.byWorkMode.OnSite.default.allOf[0].anyOf': ['Sin métodos.'],
        'expression.byWorkMode.Field': ['Falta la modalidad.'],
        'expression.byWorkMode.OnSiteX': ['Otra.'],
        expression: ['Falta la regla.'],
        failureAction: ['Solo Flag.'],
      }),
    ).toEqual({
      name: ['Ya existe.'],
      modes: { OnSite: ['Sin canales.', 'Sin métodos.'], Field: ['Falta la modalidad.'] },
      general: ['Otra.', 'Falta la regla.', 'Solo Flag.'],
    });
  });
});

import type { PostalAddress } from '@jornada/api-client';
import { FormField, controlClasses } from '@jornada/ui-web';
import type { UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The INEGI codes of the states, "01" to "32", in the order of the catalogue. */
export const STATE_CODES = [
  '01',
  '02',
  '03',
  '04',
  '05',
  '06',
  '07',
  '08',
  '09',
  '10',
  '11',
  '12',
  '13',
  '14',
  '15',
  '16',
  '17',
  '18',
  '19',
  '20',
  '21',
  '22',
  '23',
  '24',
  '25',
  '26',
  '27',
  '28',
  '29',
  '30',
  '31',
  '32',
] as const;
export type StateCode = (typeof STATE_CODES)[number];

export const isStateCode = (value: string | null): value is StateCode =>
  (STATE_CODES as readonly (string | null)[]).includes(value);

/** The fields of a postal address (06 `PostalAddress`), in the order the forms show them. */
export const ADDRESS_FIELDS = [
  'street',
  'exteriorNumber',
  'interiorNumber',
  'neighborhood',
  'postalCode',
  'municipality',
  'locality',
  'stateCode',
] as const;
export type AddressField = (typeof ADDRESS_FIELDS)[number];
export type AddressValues = Record<AddressField, string>;

export const isAddressField = (value: string): value is AddressField =>
  (ADDRESS_FIELDS as readonly string[]).includes(value);

/** The rules of each field of an address, as the API checks them (`PostalAddress.Errors`): the required ones, their lengths and the codes. */
export function addressShape(t: Translate) {
  const required = (max: number, message: string) =>
    z.string().trim().min(1, message).max(max, message);
  const optional = (max: number, message: string) => z.string().trim().max(max, message);
  return {
    street: required(
      150,
      t(($) => $.address.streetError),
    ),
    exteriorNumber: required(
      30,
      t(($) => $.address.exteriorNumberError),
    ),
    interiorNumber: optional(
      30,
      t(($) => $.address.interiorNumberError),
    ),
    neighborhood: required(
      120,
      t(($) => $.address.neighborhoodError),
    ),
    postalCode: z
      .string()
      .trim()
      .regex(
        /^\d{5}$/,
        t(($) => $.address.postalCodeError),
      ),
    municipality: required(
      120,
      t(($) => $.address.municipalityError),
    ),
    locality: optional(
      120,
      t(($) => $.address.localityError),
    ),
    stateCode: z.string().refine(
      isStateCode,
      t(($) => $.address.stateError),
    ),
  };
}

/** The values of the form of an address read from the API, or empty. */
export function addressDefaults(address?: PostalAddress | null): AddressValues {
  return {
    street: address?.street ?? '',
    exteriorNumber: address?.exteriorNumber ?? '',
    interiorNumber: address?.interiorNumber ?? '',
    neighborhood: address?.neighborhood ?? '',
    postalCode: address?.postalCode ?? '',
    municipality: address?.municipality ?? '',
    locality: address?.locality ?? '',
    stateCode: address?.stateCode ?? '',
  };
}

/** The address of a draft from the values of the form: an optional field left empty goes as null. */
export function addressOf(values: AddressValues): PostalAddress {
  return {
    street: values.street,
    exteriorNumber: values.exteriorNumber,
    interiorNumber: values.interiorNumber === '' ? null : values.interiorNumber,
    neighborhood: values.neighborhood,
    postalCode: values.postalCode,
    municipality: values.municipality,
    locality: values.locality === '' ? null : values.locality,
    stateCode: values.stateCode,
  };
}

/** The field of an address an error of the API names under its prefix (`fiscalAddress.street` is `street`), or null. */
export function addressFieldOf(path: string, prefix: string): AddressField | null {
  const [head, tail] = path.split('.', 2);
  return head === prefix && tail !== undefined && isAddressField(tail) ? tail : null;
}

/**
 * The fields of an address in a fieldset with its legend: street, numbers, neighbourhood, postal code, municipality, locality and state (named by its
 * INEGI code). Each field takes its id from `idOf`, so the summary of errors of the form links to it.
 */
export function AddressFieldset({
  legend,
  idOf,
  register,
  errors,
}: {
  legend: string;
  idOf: (field: AddressField) => string;
  register: (field: AddressField) => UseFormRegisterReturn;
  errors: Partial<Record<AddressField, { message?: string }>>;
}) {
  const { t } = useTranslation();
  const text = (
    field: Exclude<AddressField, 'stateCode'>,
    label: string,
    options: {
      required?: boolean;
      maxLength: number;
      inputMode?: 'numeric';
      autoComplete?: string;
    },
  ) => (
    <FormField
      error={errors[field]?.message}
      id={idOf(field)}
      label={label}
      required={options.required ?? false}
    >
      {(control) => (
        <input
          autoComplete={options.autoComplete ?? 'off'}
          className={controlClasses}
          inputMode={options.inputMode}
          maxLength={options.maxLength}
          {...control}
          {...register(field)}
        />
      )}
    </FormField>
  );

  return (
    <fieldset className="flex flex-col gap-4 rounded-card border border-border p-4">
      <legend className="px-1 font-semibold">{legend}</legend>
      {text(
        'street',
        t(($) => $.address.street),
        { required: true, maxLength: 150 },
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        {text(
          'exteriorNumber',
          t(($) => $.address.exteriorNumber),
          { required: true, maxLength: 30 },
        )}
        {text(
          'interiorNumber',
          t(($) => $.address.interiorNumber),
          { maxLength: 30 },
        )}
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        {text(
          'neighborhood',
          t(($) => $.address.neighborhood),
          { required: true, maxLength: 120 },
        )}
        {text(
          'postalCode',
          t(($) => $.address.postalCode),
          {
            required: true,
            maxLength: 5,
            inputMode: 'numeric',
            autoComplete: 'postal-code',
          },
        )}
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        {text(
          'municipality',
          t(($) => $.address.municipality),
          { required: true, maxLength: 120 },
        )}
        {text(
          'locality',
          t(($) => $.address.locality),
          { maxLength: 120 },
        )}
      </div>
      <FormField
        error={errors.stateCode?.message}
        id={idOf('stateCode')}
        label={t(($) => $.address.state)}
        required
      >
        {(control) => (
          <select className={controlClasses} {...control} {...register('stateCode')}>
            <option value="">{t(($) => $.address.statePlaceholder)}</option>
            {STATE_CODES.map((code) => (
              <option key={code} value={code}>
                {t(($) => $.geo.states[code])}
              </option>
            ))}
          </select>
        )}
      </FormField>
    </fieldset>
  );
}

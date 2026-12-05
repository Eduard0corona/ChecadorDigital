import type { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { NAME_MAX, isPlausibleEmail, isValidCurp, isValidPhone, phoneOf } from './person';

type Translate = ReturnType<typeof useTranslation>['t'];

/** A date as an `<input type="date">` gives it. */
export const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** A text the person may leave empty, as the API takes it: null when empty. */
export const orNull = (text: string) => (text === '' ? null : text);

/** The days a minor turns 16 and 18 as the API keeps them (D36), or none. */
export interface MinorDates {
  age16Date: string | null;
  majorityDate: string | null;
}

/**
 * The personal fields of a worker that the new worker and their record share, with the rules of the API (`EmployeeRules.PersonErrors`): the names, the
 * CURP, the email, the phone (written as the person likes and kept in E.164), the confirmation of the kiosk and the days a minor turns 16 and 18.
 * Those days go after today (D36: whoever turned them carries none), except the ones the worker already has, which the API keeps as they are
 * (`EmployeeRules.MinorDatesPassed`).
 */
export function personShape(
  t: Translate,
  today: string,
  stored: MinorDates = { age16Date: null, majorityDate: null },
) {
  const name = (required: boolean, message: string) =>
    z
      .string()
      .trim()
      .max(NAME_MAX, message)
      .refine((value) => !required || value !== '', message);
  const minorDate = (kept: string | null, message: string) =>
    z
      .string()
      .refine((value) => value === '' || DATE.test(value), message)
      .refine((value) => value === '' || value === kept || value > today, message);
  return {
    givenNames: name(
      true,
      t(($) => $.page.people.form.givenNamesError),
    ),
    familyName: name(
      true,
      t(($) => $.page.people.form.familyNameError),
    ),
    secondFamilyName: name(
      false,
      t(($) => $.page.people.form.secondFamilyNameError),
    ),
    curp: z
      .string()
      .trim()
      .toUpperCase()
      .refine(
        (value) => value === '' || isValidCurp(value),
        t(($) => $.page.people.form.curpError),
      ),
    email: z
      .string()
      .trim()
      .refine(
        (value) => value === '' || isPlausibleEmail(value),
        t(($) => $.page.people.form.emailError),
      ),
    phone: z
      .string()
      .transform(phoneOf)
      .refine(
        (value) => value === '' || isValidPhone(value),
        t(($) => $.page.people.form.phoneError),
      ),
    usesKioskOnly: z.boolean(),
    age16Date: minorDate(
      stored.age16Date,
      t(($) => $.page.people.form.age16DateError),
    ),
    majorityDate: minorDate(
      stored.majorityDate,
      t(($) => $.page.people.form.majorityDateError),
    ),
  };
}

/** The personal values the rules across fields read. */
export interface PersonValues {
  givenNames: string;
  familyName: string;
  displayName?: string;
  email: string;
  phone: string;
  usesKioskOnly: boolean;
  age16Date: string;
  majorityDate: string;
}

/**
 * The rules of the API across the personal fields: without email nor phone the person confirms the kiosk (RF-ADM-006 CA1); the short name, written or
 * made of the given names and the family name, fits in 100 characters; and who has not turned 16 has not turned 18 either, and turns 18 after 16 (D36).
 */
export function checkPerson(values: PersonValues, context: z.RefinementCtx, t: Translate) {
  if (values.email === '' && values.phone === '' && !values.usesKioskOnly) {
    context.addIssue({
      code: 'custom',
      path: ['usesKioskOnly'],
      message: t(($) => $.page.people.form.kioskError),
    });
  }

  if (
    (values.displayName ?? '') === '' &&
    `${values.givenNames} ${values.familyName}`.length > NAME_MAX
  ) {
    context.addIssue({
      code: 'custom',
      path: ['familyName'],
      message: t(($) => $.page.people.form.displayNameError),
    });
  }

  if (values.age16Date !== '' && values.majorityDate === '') {
    context.addIssue({
      code: 'custom',
      path: ['majorityDate'],
      message: t(($) => $.page.people.form.majorityNeeded),
    });
  } else if (
    values.age16Date !== '' &&
    values.majorityDate !== '' &&
    values.majorityDate <= values.age16Date
  ) {
    context.addIssue({
      code: 'custom',
      path: ['majorityDate'],
      message: t(($) => $.page.people.form.majorityOrder),
    });
  }
}

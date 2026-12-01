import type { FieldErrors, FieldValues, Resolver } from 'react-hook-form';
import type { ZodType } from 'zod';

/**
 * The resolver of React Hook Form for a Zod schema (05 §15.2: forms validate with Zod, the same schemas as the client of the API): the values the
 * schema returns (transformed: "15" of an input becomes 15), or one error per field with the message of its first issue. A few lines here instead of
 * @hookform/resolvers and its peers.
 */
export function zodResolver<TInput extends FieldValues, TOutput extends FieldValues = TInput>(
  schema: ZodType<TOutput, TInput>,
): Resolver<TInput, unknown, TOutput> {
  return (values) => {
    const result = schema.safeParse(values);
    if (result.success) {
      return { values: result.data, errors: {} };
    }

    const errors: Record<string, { type: string; message: string }> = {};
    for (const issue of result.error.issues) {
      const path = issue.path.join('.');
      errors[path] ??= { type: issue.code, message: issue.message };
    }

    return { values: {}, errors: errors as FieldErrors<TInput> };
  };
}

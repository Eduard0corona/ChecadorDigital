import type { FieldErrors, FieldValues, Resolver } from 'react-hook-form';
import type { ZodType } from 'zod';

/**
 * The resolver of React Hook Form for a Zod schema (05 §15.2: forms validate with Zod, the same schemas as the client of the API): the values the
 * schema returns (transformed: "15" of an input becomes 15), or the message of the first issue of each field, nested the way React Hook Form reads
 * them (`errors.jornada.inicio`, `errors.breaks[0].start`); an issue of the whole object (a refine without a path) goes to `errors.root`. A few lines
 * here instead of @hookform/resolvers and its peers.
 */
export function zodResolver<TInput extends FieldValues, TOutput extends FieldValues = TInput>(
  schema: ZodType<TOutput, TInput>,
): Resolver<TInput, unknown, TOutput> {
  return (values) => {
    const result = schema.safeParse(values);
    if (result.success) {
      return { values: result.data, errors: {} };
    }

    const errors: Record<string, unknown> = {};
    for (const issue of result.error.issues) {
      const path =
        issue.path.length === 0
          ? ['root']
          : issue.path.map((segment) => (typeof segment === 'symbol' ? String(segment) : segment));
      setOnce(errors, path, { type: issue.code, message: issue.message });
    }

    return { values: {}, errors: errors as FieldErrors<TInput> };
  };
}

/** Puts the error at its path, creating objects (or arrays, for numeric segments) on the way; the first error of a field wins. */
function setOnce(
  target: Record<string | number, unknown>,
  path: (string | number)[],
  error: { type: string; message: string },
) {
  let node = target;
  for (const [index, segment] of path.entries()) {
    if (index === path.length - 1) {
      node[segment] ??= error;
      return;
    }

    const next = path[index + 1];
    node[segment] ??= typeof next === 'number' ? [] : {};
    node = node[segment] as Record<string | number, unknown>;
  }
}

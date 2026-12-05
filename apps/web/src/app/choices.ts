import { useEffect } from 'react';
import {
  useWatch,
  type FieldPathByValue,
  type FieldValues,
  type PathValue,
  type UseFormReturn,
} from 'react-hook-form';

/** Whether a list read by pages is read whole and at rest: no page to come, no failure and no reading in flight. */
export const readWhole = (query: {
  isSuccess: boolean;
  hasNextPage: boolean;
  isFetching: boolean;
}) => query.isSuccess && !query.hasNextPage && !query.isFetching;

/**
 * A choice of a select that its options no longer offer once they are read whole (it became inactive, as a 409 `ReferenceInactive` says, or it no
 * longer exists) leaves the value of the form too, and its field says why: the select already shows its first option, and the form would otherwise
 * send the old choice again and get the same 409. `offered` is null while the options are not read whole.
 */
export function useLeaveGoneChoice<V extends FieldValues, C, T>(
  form: UseFormReturn<V, C, T>,
  name: FieldPathByValue<V, string>,
  offered: readonly string[] | null,
  message: string,
) {
  const chosen = useWatch({ control: form.control, name }) as string;
  const gone = offered !== null && chosen !== '' && !offered.includes(chosen);
  useEffect(() => {
    if (gone) {
      form.setValue(name, '' as PathValue<V, typeof name>);
      form.setError(name, { message });
    }
  }, [gone, form, name, message]);
}

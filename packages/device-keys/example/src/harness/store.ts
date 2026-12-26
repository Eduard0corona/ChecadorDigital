import { RESULTS_FORMAT, resultsToJson } from '../core/results';
import type { HarnessResults } from '../core/results';
import { readDocument, writeDocument } from './files';

/** Kept in the document directory so the results survive the app being closed and the phone being rebooted. */
export const RESULTS_FILE_NAME = 'jornada-spike-results.json';

export async function loadSavedResults(): Promise<HarnessResults | null> {
  const text = await readDocument(RESULTS_FILE_NAME);
  if (text === null) return null;
  try {
    const parsed = JSON.parse(text) as Partial<HarnessResults> | null;
    return parsed?.format === RESULTS_FORMAT ? (parsed as HarnessResults) : null;
  } catch {
    return null;
  }
}

/** Writes the results file and returns its URI (used by "Compartir resultados"). */
export async function saveResults(results: HarnessResults): Promise<string> {
  return writeDocument(RESULTS_FILE_NAME, resultsToJson(results));
}

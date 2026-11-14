/**
 * Restricted JSON Canonicalization Scheme (RFC 8785) for the signed punch envelope (05 §5.3, 07 §4.3).
 *
 * The signature of a punch covers `UTF-8(JCS(envelope))`. The server rebuilds the same bytes from the JSON it receives,
 * so this canonicalizer and the server one must agree byte for byte. To make that cheap and checkable, the domain is
 * deliberately smaller than full RFC 8785:
 *
 * - object keys are ASCII only; values are string, SAFE integer (|n| <= 2^53-1), boolean, null, object and array;
 * - NO floating point numbers (coordinates travel as strings, monotonic nanoseconds as strings), no `-0`, no
 *   `NaN`/`Infinity`, and nothing that is not JSON (`undefined`, functions, symbols, `bigint`, `Date`, `Map`, ...);
 * - no lone UTF-16 surrogates in strings;
 * - keys sorted by UTF-16 code unit (for ASCII keys, the same as byte order), no whitespace;
 * - strings use the minimal escape set: `"` and `\`, the short forms `\b \t \n \f \r`, and `\u00xx` (lowercase
 *   hexadecimal) for the other control characters U+0000..U+001F. Everything else, including `<`, `>`, `&`, U+007F,
 *   U+2028, U+2029 and every non-ASCII character, is written literally.
 *
 * On this domain the output equals Python's
 * `json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)`, which is what makes an independent
 * verifier of a few lines possible.
 *
 * A JavaScript object cannot hold duplicate keys, so "no duplicate keys" is guaranteed by construction here; it only
 * has to be enforced by whoever parses JSON TEXT (this package never parses).
 *
 * Errors name the PATH of the offending value (for example `$.time.monotonicNs`) and never include the value itself,
 * because an envelope carries personal data.
 */
import { encodeUtf8, findLoneSurrogate } from './utf8';

export type JcsErrorCode =
  | 'JCS_UNSUPPORTED_VALUE'
  | 'JCS_NOT_SAFE_INTEGER'
  | 'JCS_NEGATIVE_ZERO'
  | 'JCS_NON_ASCII_KEY'
  | 'JCS_LONE_SURROGATE'
  | 'JCS_NOT_PLAIN_OBJECT'
  | 'JCS_INVALID_ARRAY'
  | 'JCS_MAX_DEPTH';

export class JcsError extends Error {
  readonly code: JcsErrorCode;
  /** Where in the input the problem is, as `$`, `$.key` and `$.list[2]`. Never contains values. */
  readonly path: string;

  constructor(code: JcsErrorCode, path: string, detail: string) {
    super(`${detail} at ${path}`);
    this.name = 'JcsError';
    this.code = code;
    this.path = path;
  }
}

/**
 * Deepest nesting accepted. The punch envelope is 4 levels deep; the limit exists so that a cyclic or hostile
 * structure fails with a clear error instead of overflowing the stack.
 */
export const JCS_MAX_DEPTH = 32;

const SHORT_ESCAPES: Readonly<Record<number, string>> = {
  0x08: '\\b',
  0x09: '\\t',
  0x0a: '\\n',
  0x0c: '\\f',
  0x0d: '\\r',
};

function hex4(unit: number): string {
  return unit.toString(16).padStart(4, '0');
}

function quote(text: string, path: string): string {
  if (findLoneSurrogate(text) !== -1) {
    throw new JcsError('JCS_LONE_SURROGATE', path, 'String contains a lone surrogate');
  }
  let out = '"';
  let literalStart = 0;
  for (let i = 0; i < text.length; i += 1) {
    const unit = text.charCodeAt(i);
    let escape: string | undefined;
    if (unit === 0x22) {
      escape = '\\"';
    } else if (unit === 0x5c) {
      escape = '\\\\';
    } else if (unit < 0x20) {
      escape = SHORT_ESCAPES[unit] ?? `\\u${hex4(unit)}`;
    }
    if (escape !== undefined) {
      out += text.slice(literalStart, i) + escape;
      literalStart = i + 1;
    }
  }
  return `${out}${text.slice(literalStart)}"`;
}

function isAscii(text: string): boolean {
  for (let i = 0; i < text.length; i += 1) {
    if (text.charCodeAt(i) > 0x7f) {
      return false;
    }
  }
  return true;
}

function compareCodeUnits(a: string, b: string): number {
  // Relational operators on strings compare UTF-16 code units, as RFC 8785 §3.2.3 requires.
  if (a < b) {
    return -1;
  }
  return a > b ? 1 : 0;
}

function describeUnsupported(value: unknown): string {
  if (value === undefined) {
    return 'undefined is not a JSON value';
  }
  if (typeof value === 'bigint') {
    return 'bigint is not allowed (send large integers as strings)';
  }
  if (typeof value === 'function') {
    return 'function is not a JSON value';
  }
  if (typeof value === 'symbol') {
    return 'symbol is not a JSON value';
  }
  return 'unsupported value';
}

function serialize(value: unknown, path: string, depth: number): string {
  if (value === null) {
    return 'null';
  }
  switch (typeof value) {
    case 'string':
      return quote(value, path);
    case 'boolean':
      return value ? 'true' : 'false';
    case 'number': {
      if (Object.is(value, -0)) {
        throw new JcsError('JCS_NEGATIVE_ZERO', path, 'Negative zero is not allowed');
      }
      if (!Number.isSafeInteger(value)) {
        throw new JcsError(
          'JCS_NOT_SAFE_INTEGER',
          path,
          'Only integers within +/-(2^53-1) are allowed (no floating point, NaN or Infinity)',
        );
      }
      return String(value);
    }
    case 'object':
      break;
    default:
      throw new JcsError('JCS_UNSUPPORTED_VALUE', path, describeUnsupported(value));
  }

  if (depth >= JCS_MAX_DEPTH) {
    throw new JcsError('JCS_MAX_DEPTH', path, `Nesting is deeper than ${String(JCS_MAX_DEPTH)}`);
  }

  if (Array.isArray(value)) {
    // A dense array has exactly its indices as own keys: this rejects holes and extra properties, which JSON would
    // silently drop or turn into null.
    if (Object.keys(value).length !== value.length) {
      throw new JcsError(
        'JCS_INVALID_ARRAY',
        path,
        'Array must be dense and have no extra properties',
      );
    }
    const items: string[] = [];
    for (let i = 0; i < value.length; i += 1) {
      items.push(serialize(value[i], `${path}[${String(i)}]`, depth + 1));
    }
    return `[${items.join(',')}]`;
  }

  const prototype = Object.getPrototypeOf(value) as unknown;
  if (prototype !== Object.prototype && prototype !== null) {
    throw new JcsError(
      'JCS_NOT_PLAIN_OBJECT',
      path,
      'Only plain objects are allowed (not Date, Map, Set, typed arrays or class instances)',
    );
  }
  if (Object.getOwnPropertySymbols(value).length > 0) {
    throw new JcsError('JCS_NOT_PLAIN_OBJECT', path, 'Symbol keys are not allowed');
  }

  const record = value as Record<string, unknown>;
  const keys = Object.keys(record).sort(compareCodeUnits);
  const members: string[] = [];
  for (const key of keys) {
    if (!isAscii(key)) {
      throw new JcsError('JCS_NON_ASCII_KEY', path, 'Object keys must be ASCII');
    }
    const memberPath = `${path}.${key}`;
    const descriptor = Object.getOwnPropertyDescriptor(record, key);
    if (descriptor === undefined || 'get' in descriptor || 'set' in descriptor) {
      throw new JcsError('JCS_NOT_PLAIN_OBJECT', memberPath, 'Accessor properties are not allowed');
    }
    members.push(`${quote(key, memberPath)}:${serialize(descriptor.value, memberPath, depth + 1)}`);
  }
  return `{${members.join(',')}}`;
}

/**
 * Canonical JSON text of `value` (the JCS of 05 §5.3). Throws {@link JcsError} when the value is outside the
 * restricted domain.
 */
export function canonicalizeJcs(value: unknown): string {
  return serialize(value, '$', 0);
}

/** `UTF-8(JCS(value))`: the exact bytes that get signed and hashed. */
export function canonicalizeJcsToUtf8(value: unknown): Uint8Array {
  return encodeUtf8(canonicalizeJcs(value));
}

#!/usr/bin/env python3
"""Reference verifier of jornada-ledger/v1 (05 §5.3, §5.7; TST-044). Python standard library only.

It is the independent implementation the C# one (src/Tools/Jornada.Verifier) is checked against: the canonical form is
Python's own json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False) under the restrictions of 05 §5.3
(ASCII keys, integers in +-(2^53-1), no floating point, at most 64 levels of nesting), and the hashes are recomputed from the specification, not from
the C# code. CI runs it over the golden vectors:

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/v1

The names of the errors and of the breaks are those of the vectors and of the C# enums CanonicalJsonError and ChainBreak.
"""

import datetime
import hashlib
import json
import re
import sys
from pathlib import Path

SPEC = "jornada-ledger/v1"
MAX_SAFE = 2**53 - 1
MAX_DEPTH = 64
CROCKFORD = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"
ENVELOPE_KEYS = sorted(["v", "tenant", "employer", "employee", "seq", "type", "source", "recordedAt", "body"])
UUID = re.compile(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")
TYPE = re.compile(r"[A-Za-z][A-Za-z0-9]{0,31}")
INSTANT = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}Z")


class CanonicalError(ValueError):
    """A JSON text without a canonical form; error is the name in the vectors."""

    def __init__(self, error):
        super().__init__(error)
        self.error = error


def _refuse_float(_text):
    raise CanonicalError("NotAnInteger")


def _refuse_constant(_text):
    raise CanonicalError("InvalidJson")


def _integer(text):
    # More digits than 2^53 - 1 is never safe; checked before int(), which refuses more than 4300 digits with a ValueError (Python 3.11+).
    if len(text.lstrip("-")) > len(str(MAX_SAFE)):
        raise CanonicalError("UnsafeInteger")
    return int(text)


def _object(pairs):
    result = {}
    for key, value in pairs:
        if not key.isascii():
            raise CanonicalError("NonAsciiKey")
        if key in result:
            raise CanonicalError("DuplicateKey")
        result[key] = value
    return result


def _check(value):
    if type(value) is int and not -MAX_SAFE <= value <= MAX_SAFE:
        raise CanonicalError("UnsafeInteger")
    if isinstance(value, str) and any("\ud800" <= character <= "\udfff" for character in value):
        raise CanonicalError("LoneSurrogate")
    if isinstance(value, dict):
        for item in value.values():
            _check(item)
    if isinstance(value, list):
        for item in value:
            _check(item)


def _depth(text):
    """The deepest nesting of objects and arrays of a JSON text (the outermost is 1), counted outside its strings."""
    depth = deepest = 0
    in_string = escaped = False
    for character in text:
        if in_string:
            if escaped:
                escaped = False
            elif character == "\\":
                escaped = True
            elif character == '"':
                in_string = False
        elif character == '"':
            in_string = True
        elif character in "[{":
            depth += 1
            deepest = max(deepest, depth)
        elif character in "]}":
            depth -= 1
    return deepest


def canonicalize(data):
    """The canonical UTF-8 bytes of a JSON text, or CanonicalError."""
    try:
        text = data.decode("utf-8")
        if _depth(text) > MAX_DEPTH:
            raise CanonicalError("InvalidJson")
        # The whole text is JSON before any restriction is looked at, as in the C# implementation (JsonDocument.Parse, then the writer): a text
        # with a syntax error is InvalidJson even when a fraction or a repeated key comes before the error.
        json.loads(text, parse_int=len, parse_constant=_refuse_constant)
        value = json.loads(text, parse_float=_refuse_float, parse_int=_integer, parse_constant=_refuse_constant, object_pairs_hook=_object)
    except CanonicalError:
        raise
    except ValueError as error:
        raise CanonicalError("InvalidJson") from error
    _check(value)
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8")


def genesis(tenant, employee):
    return hashlib.sha256(f"{SPEC}|genesis|{tenant}|{employee}".encode("utf-8")).digest()


def entry_hash(prev_hash, canonical):
    return hashlib.sha256(prev_hash + canonical).digest()


def fingerprint(hash_bytes):
    bits = int.from_bytes(hash_bytes[:5], "big")
    return "".join(CROCKFORD[(bits >> (5 * (7 - index))) & 31] for index in range(8))


def parse_entry(canonical):
    """The envelope of an entry of version 1, or None when the bytes are not one."""
    entry = json.loads(canonical.decode("utf-8"))
    if not isinstance(entry, dict) or sorted(entry) != ENVELOPE_KEYS:
        return None
    ids_ok = all(isinstance(entry[name], str) and UUID.fullmatch(entry[name]) for name in ("tenant", "employer", "employee", "source"))
    integers_ok = type(entry["v"]) is int and entry["v"] == 1 and type(entry["seq"]) is int and entry["seq"] >= 1
    type_ok = isinstance(entry["type"], str) and TYPE.fullmatch(entry["type"])
    instant_ok = isinstance(entry["recordedAt"], str) and INSTANT.fullmatch(entry["recordedAt"])
    if instant_ok:
        try:
            datetime.datetime.strptime(entry["recordedAt"], "%Y-%m-%dT%H:%M:%S.%fZ")
        except ValueError:
            instant_ok = False
    if not (ids_ok and integers_ok and type_ok and instant_ok and isinstance(entry["body"], dict)):
        return None
    return entry


def _break(tenant, employee, entry, expected_seq, previous):
    if entry["seq"] != expected_seq:
        return "SeqGap"
    if entry["prevHash"] != previous:
        return "PrevHashMismatch"
    if entry_hash(entry["prevHash"], entry["canonical"]) != entry["entryHash"]:
        return "EntryHashMismatch"
    try:
        if canonicalize(entry["canonical"]) != entry["canonical"]:
            return "NotCanonical"
    except CanonicalError:
        return "NotCanonical"
    envelope = parse_entry(entry["canonical"])
    if envelope is None:
        return "MalformedEntry"
    if envelope["tenant"] != tenant or envelope["employee"] != employee:
        return "WrongChain"
    return "SeqMismatch" if envelope["seq"] != entry["seq"] else None


def verify_chain(tenant, employee, entries, head=None, from_seq=1, previous=None):
    """(count, brokenAtSeq, break) of a chain: entries hold seq, canonical, prevHash and entryHash as bytes."""
    previous = genesis(tenant, employee) if previous is None else previous
    expected_seq = from_seq
    count = 0
    for entry in entries:
        reason = _break(tenant, employee, entry, expected_seq, previous)
        if reason is not None:
            return count, expected_seq, reason
        previous = entry["entryHash"]
        expected_seq += 1
        count += 1
    if head is not None:
        if head["lastSeq"] > expected_seq - 1:
            return count, expected_seq, "SeqGap"
        if head["lastSeq"] != expected_seq - 1 or head["lastEntryHash"] != previous:
            return count, expected_seq - 1, "HeadMismatch"
    return count, None, None


def _stored(entry):
    return {
        "seq": entry["seq"],
        "canonical": entry["canonical"].encode("utf-8"),
        "prevHash": bytes.fromhex(entry["prevHash"]),
        "entryHash": bytes.fromhex(entry["entryHash"]),
    }


def check_vectors(directory):
    failures = []
    jcs = json.loads((directory / "jcs.json").read_text(encoding="utf-8"))
    for case in jcs["valid"]:
        if canonicalize(case["input"].encode("utf-8")) != case["canonical"].encode("utf-8"):
            failures.append(f"jcs valid {case['name']}")
    for case in jcs["invalid"]:
        try:
            canonicalize(bytes.fromhex(case["inputHex"]) if "inputHex" in case else case["input"].encode("utf-8"))
            failures.append(f"jcs invalid {case['name']}: accepted")
        except CanonicalError as error:
            if error.error != case["error"]:
                failures.append(f"jcs invalid {case['name']}: {error.error}")

    chain = json.loads((directory / "chain.json").read_text(encoding="utf-8"))
    tenant, employee = chain["tenant"], chain["employee"]
    previous = genesis(tenant, employee)
    if previous.hex() != chain["genesis"]:
        failures.append("chain genesis")
    for entry in chain["entries"]:
        canonical = canonicalize(json.dumps(entry["entry"]).encode("utf-8"))
        stored = _stored(entry)
        computed = entry_hash(previous, canonical)
        if canonical != stored["canonical"] or stored["prevHash"] != previous or computed != stored["entryHash"]:
            failures.append(f"chain entry {entry['seq']}")
        if fingerprint(computed) != entry["fingerprint"]:
            failures.append(f"chain fingerprint {entry['seq']}")
        previous = computed
    head = {"lastSeq": chain["head"]["lastSeq"], "lastEntryHash": bytes.fromhex(chain["head"]["lastEntryHash"])}
    if verify_chain(tenant, employee, [_stored(entry) for entry in chain["entries"]], head) != (len(chain["entries"]), None, None):
        failures.append("chain verification")

    broken = json.loads((directory / "broken.json").read_text(encoding="utf-8"))
    for case in broken["cases"]:
        head = case.get("head")
        if head is not None:
            head = {"lastSeq": head["lastSeq"], "lastEntryHash": bytes.fromhex(head["lastEntryHash"])}
        start = case.get("previousEntryHash")
        result = verify_chain(
            broken["tenant"],
            broken["employee"],
            [_stored(entry) for entry in case["entries"]],
            head,
            case.get("fromSeq", 1),
            None if start is None else bytes.fromhex(start),
        )
        expected = case["expected"]
        if result != (expected["count"], expected["brokenAtSeq"], expected["break"]):
            failures.append(f"broken {case['name']}: {result}")
    return failures


def main(arguments):
    if len(arguments) != 2 or arguments[0] != "check-vectors":
        print("usage: jornada_ledger_ref.py check-vectors <vectors/v1>", file=sys.stderr)
        return 2
    failures = check_vectors(Path(arguments[1]))
    for failure in failures:
        print(f"FAIL {failure}")
    print("OK: los vectores de jornada-ledger/v1 coinciden." if not failures else f"{len(failures)} vector(es) no coinciden.")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

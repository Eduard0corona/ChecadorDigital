#!/usr/bin/env python3
"""Reference verifier of jornada-ledger/v1 (05 §5.3, §5.7; TST-044) and of jornada-audit/v1 (05 §5.2, SEC-045). Python standard library only.

It is the independent implementation the C# one (src/Tools/Jornada.Verifier) is checked against: the canonical form is
Python's own json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False) under the restrictions of 05 §5.3
(ASCII keys, integers in +-(2^53-1), no floating point, at most 64 levels of nesting), and the hashes are recomputed from the specification, not from
the C# code. The audit log of a tenant uses the same algorithm with its own envelope and genesis. CI runs it over the golden vectors of each one
(the spec of chain.json says which):

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/v1
    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/audit-v1

It also recomputes jornada-anchor/v1 (05 §5.6, ADR-IMP-009): the RFC 6962 Merkle trees of the daily anchor and the chain of anchor.json documents.
Its vectors hold, besides the chain, the RFC 6962 roots and audit paths of merkle.json:

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/anchor-v1

The names of the errors and of the breaks are those of the vectors and of the C# enums CanonicalJsonError, ChainBreak and AnchorBreak.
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

AUDIT_SPEC = "jornada-audit/v1"
AUDIT_KEYS = sorted(["v", "tenant", "seq", "occurredAt", "actor", "action", "entity", "scope", "changes", "reason", "ipCommitment"])
ACTOR_KEYS = sorted(["kind", "user", "role", "supportGrant"])
ENTITY_KEYS = sorted(["type", "id"])
# The lengths are those of the columns of 06 ENT-AuditEntry; every character admitted is ASCII, so code points and UTF-16 units count the same.
ACTOR_KIND = re.compile(r"[A-Za-z][A-Za-z0-9]{0,15}")
SHORT_NAME = re.compile(r"[A-Za-z][A-Za-z0-9]{0,31}")
LONG_NAME = re.compile(r"[A-Za-z][A-Za-z0-9]{0,63}")
ENTITY_ID = re.compile(r"[!-~]{1,64}")
HASH = re.compile(r"[0-9a-f]{64}")

ANCHOR_SPEC = "jornada-anchor/v1"
ANCHOR_KEYS = sorted(["v", "tenant", "date", "basis", "prevAnchorSha256", "employers", "audit", "tenantRoot", "generatedAt", "generator"])
LEAF_KEYS = sorted(["employee", "seq", "entryHash"])
EMPLOYER_KEYS = sorted(["employer", "leafCount", "root"])
AUDIT_HEAD_KEYS = sorted(["seq", "entryHash"])
DATE = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}")
GENERATOR = re.compile(r"[!-~]{1,48}")
MAX_INT32 = 2**31 - 1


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


def _matches(value, form, nullable=False):
    return (nullable and value is None) or (isinstance(value, str) and form.fullmatch(value) is not None)


def _instant(value):
    if not _matches(value, INSTANT):
        return False
    try:
        datetime.datetime.strptime(value, "%Y-%m-%dT%H:%M:%S.%fZ")
    except ValueError:
        return False
    return True


def _version_and_seq(entry):
    return type(entry["v"]) is int and entry["v"] == 1 and type(entry["seq"]) is int and entry["seq"] >= 1


def parse_entry(canonical):
    """The envelope of an entry of jornada-ledger/v1, or None when the bytes are not one."""
    entry = json.loads(canonical.decode("utf-8"))
    if not isinstance(entry, dict) or sorted(entry) != ENVELOPE_KEYS:
        return None
    ids_ok = all(_matches(entry[name], UUID) for name in ("tenant", "employer", "employee", "source"))
    if not (ids_ok and _version_and_seq(entry) and _matches(entry["type"], TYPE) and _instant(entry["recordedAt"]) and isinstance(entry["body"], dict)):
        return None
    return entry


def parse_audit_entry(canonical):
    """The envelope of an entry of jornada-audit/v1, or None when the bytes are not one."""
    entry = json.loads(canonical.decode("utf-8"))
    if not isinstance(entry, dict) or sorted(entry) != AUDIT_KEYS:
        return None
    actor, entity = entry["actor"], entry["entity"]
    if not (isinstance(actor, dict) and sorted(actor) == ACTOR_KEYS and isinstance(entity, dict) and sorted(entity) == ENTITY_KEYS):
        return None
    actor_ok = (
        _matches(actor["kind"], ACTOR_KIND)
        and _matches(actor["user"], UUID, nullable=True)
        and _matches(actor["role"], SHORT_NAME, nullable=True)
        and _matches(actor["supportGrant"], UUID, nullable=True)
    )
    entity_ok = _matches(entity["type"], LONG_NAME) and _matches(entity["id"], ENTITY_ID)
    rest_ok = (
        _matches(entry["tenant"], UUID)
        and _instant(entry["occurredAt"])
        and _matches(entry["action"], LONG_NAME)
        and (entry["scope"] is None or isinstance(entry["scope"], dict))
        and (entry["changes"] is None or isinstance(entry["changes"], list))
        and (entry["reason"] is None or isinstance(entry["reason"], str))
        and _matches(entry["ipCommitment"], HASH, nullable=True)
    )
    if not (_version_and_seq(entry) and actor_ok and entity_ok and rest_ok):
        return None
    return entry


def _ledger_envelope(tenant, employee):
    def check(entry):
        envelope = parse_entry(entry["canonical"])
        if envelope is None:
            return "MalformedEntry"
        if envelope["tenant"] != tenant or envelope["employee"] != employee:
            return "WrongChain"
        return "SeqMismatch" if envelope["seq"] != entry["seq"] else None

    return check


def _audit_envelope(tenant):
    def check(entry):
        envelope = parse_audit_entry(entry["canonical"])
        if envelope is None:
            return "MalformedEntry"
        if envelope["tenant"] != tenant:
            return "WrongChain"
        return "SeqMismatch" if envelope["seq"] != entry["seq"] else None

    return check


def _break(entry, expected_seq, previous, envelope):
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
    return envelope(entry)


def _walk(entries, head, from_seq, previous, envelope):
    expected_seq = from_seq
    count = 0
    for entry in entries:
        reason = _break(entry, expected_seq, previous, envelope)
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


def verify_chain(tenant, employee, entries, head=None, from_seq=1, previous=None):
    """(count, brokenAtSeq, break) of the chain of a worker: entries hold seq, canonical, prevHash and entryHash as bytes."""
    previous = genesis(tenant, employee) if previous is None else previous
    return _walk(entries, head, from_seq, previous, _ledger_envelope(tenant, employee))


def audit_genesis(tenant):
    return hashlib.sha256(f"{AUDIT_SPEC}|genesis|{tenant}".encode("utf-8")).digest()


def verify_audit_chain(tenant, entries, head=None, from_seq=1, previous=None):
    """(count, brokenAtSeq, break) of the audit log of a tenant, with the same walk and breaks as verify_chain."""
    previous = audit_genesis(tenant) if previous is None else previous
    return _walk(entries, head, from_seq, previous, _audit_envelope(tenant))


# --- jornada-anchor/v1 (05 §5.6, ADR-IMP-009) -------------------------------------------------------------------------------------------------------


class AnchorFormatError(ValueError):
    """Bytes that are not a document, a leaf or a leaves file of jornada-anchor/v1."""


def _dumps(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8")


def merkle_leaf(data):
    """RFC 6962 §2.1: the hash of a leaf, SHA-256(0x00 || data)."""
    return hashlib.sha256(b"\x00" + data).digest()


def merkle_node(left, right):
    """RFC 6962 §2.1: the hash of a node, SHA-256(0x01 || left || right)."""
    return hashlib.sha256(b"\x01" + left + right).digest()


def _split(count):
    split = 1
    while split * 2 < count:
        split *= 2
    return split


def merkle_root(hashes):
    """MTH of RFC 6962 §2.1 over the hashes of the leaves; SHA-256("") without leaves."""
    if not hashes:
        return hashlib.sha256(b"").digest()
    if len(hashes) == 1:
        return hashes[0]
    k = _split(len(hashes))
    return merkle_node(merkle_root(hashes[:k]), merkle_root(hashes[k:]))


def audit_path(index, hashes):
    """PATH(m, D[n]) of RFC 6962 §2.1.1: the siblings from the leaf up to the root."""
    if len(hashes) == 1:
        return []
    k = _split(len(hashes))
    if index < k:
        return audit_path(index, hashes[:k]) + [merkle_root(hashes[k:])]
    return audit_path(index - k, hashes[k:]) + [merkle_root(hashes[:k])]


def verify_inclusion(leaf_hash, index, size, path, root):
    """RFC 9162 §2.1.3.2: whether path proves that leaf_hash is leaf index of a tree of size leaves with this root."""
    if not 0 <= index < size or len(leaf_hash) != 32 or len(root) != 32:
        return False
    fn, sn, r = index, size - 1, leaf_hash
    for p in path:
        if sn == 0 or len(p) != 32:
            return False
        if fn & 1 or fn == sn:
            r = merkle_node(p, r)
            while not fn & 1 and fn != 0:
                fn >>= 1
                sn >>= 1
        else:
            r = merkle_node(r, p)
        fn >>= 1
        sn >>= 1
    return sn == 0 and r == root


def anchor_genesis(tenant):
    return hashlib.sha256(f"{ANCHOR_SPEC}|genesis|{tenant}".encode("utf-8")).digest()


def leaf_data(employee, seq, entry_hash_bytes):
    """The data of a leaf of the tree of an employer: the canonical form of {"employee","entryHash","seq"}, the hash in lowercase hex."""
    return _dumps({"employee": employee, "entryHash": entry_hash_bytes.hex(), "seq": seq})


def employer_element(employer, leaves):
    """{"employer","leafCount","root"} from leaves (employee, seq, entryHash bytes) in any order: the tree sorts them by employee."""
    ordered = sorted(leaves, key=lambda leaf: leaf[0])
    if not ordered or len({leaf[0] for leaf in ordered}) != len(ordered):
        raise ValueError("an employer has one leaf per employee, and at least one")
    root = merkle_root([merkle_leaf(leaf_data(*leaf)) for leaf in ordered])
    return {"employer": employer, "leafCount": len(ordered), "root": root.hex()}


def tenant_leaf_hashes(employers, audit):
    """The leaves of the tenant tree: the canonical form of each employer element, in the order of the document, then the audit head."""
    return [merkle_leaf(_dumps(employer)) for employer in employers] + [merkle_leaf(_dumps(audit))]


def tenant_root(employers, audit):
    return merkle_root(tenant_leaf_hashes(employers, audit))


def leaves_file(leaves):
    """The uncompressed leaves file of an employer: the canonical form of each leaf, sorted by employee, each one ended by a line feed."""
    return b"".join(leaf_data(*leaf) + b"\n" for leaf in sorted(leaves, key=lambda leaf: leaf[0]))


def _hash_text(value):
    return isinstance(value, str) and HASH.fullmatch(value) is not None


def _keys(value, keys):
    return isinstance(value, dict) and sorted(value) == keys


def _date(value):
    if not _matches(value, DATE):
        return None
    try:
        return datetime.date.fromisoformat(value)
    except ValueError:
        return None


def parse_leaf(canonical):
    leaf = json.loads(canonical.decode("utf-8"))
    if not (_keys(leaf, LEAF_KEYS) and _matches(leaf["employee"], UUID) and type(leaf["seq"]) is int and leaf["seq"] >= 1 and _hash_text(leaf["entryHash"])):
        raise AnchorFormatError("not a leaf")
    return leaf


def parse_leaves_file(data):
    leaves = []
    rest = data
    while rest:
        end = rest.find(b"\n")
        if end < 0:
            raise AnchorFormatError("a line without a line feed")
        line, rest = rest[:end], rest[end + 1:]
        try:
            if canonicalize(line) != line:
                raise AnchorFormatError("a line that is not canonical")
        except CanonicalError as error:
            raise AnchorFormatError("a line that is not canonical") from error
        leaf = parse_leaf(line)
        if leaves and leaves[-1]["employee"] >= leaf["employee"]:
            raise AnchorFormatError("leaves out of order")
        leaves.append(leaf)
    return leaves


def parse_anchor(canonical):
    """The document anchor.json of jornada-anchor/v1, or AnchorFormatError."""
    try:
        anchor = json.loads(canonical.decode("utf-8"))
    except ValueError as error:
        raise AnchorFormatError("not JSON") from error
    if not _keys(anchor, ANCHOR_KEYS):
        raise AnchorFormatError("keys")
    date = _date(anchor["date"])
    ok = (
        type(anchor["v"]) is int and anchor["v"] == 1
        and _matches(anchor["tenant"], UUID)
        and date is not None
        and anchor["basis"] == "UTC"
        and _hash_text(anchor["prevAnchorSha256"])
        and _hash_text(anchor["tenantRoot"])
        and _instant(anchor["generatedAt"])
        and _matches(anchor["generator"], GENERATOR)
        and isinstance(anchor["employers"], list)
        and _keys(anchor["audit"], AUDIT_HEAD_KEYS)
    )
    if not ok:
        raise AnchorFormatError("document")
    audit = anchor["audit"]
    if not (type(audit["seq"]) is int and audit["seq"] >= 0 and _hash_text(audit["entryHash"])):
        raise AnchorFormatError("audit head")
    previous = None
    for employer in anchor["employers"]:
        if not (_keys(employer, EMPLOYER_KEYS) and _matches(employer["employer"], UUID) and _hash_text(employer["root"])
                and type(employer["leafCount"]) is int and 1 <= employer["leafCount"] <= MAX_INT32):
            raise AnchorFormatError("employer")
        if previous is not None and previous >= employer["employer"]:
            raise AnchorFormatError("employers out of order")
        previous = employer["employer"]
    anchor["_date"] = date
    return anchor


def _anchor_break(tenant, data, leaves, expected, previous):
    try:
        if canonicalize(data) != data:
            return "NotCanonical", None
    except CanonicalError:
        return "NotCanonical", None
    try:
        anchor = parse_anchor(data)
    except AnchorFormatError:
        return "MalformedAnchor", None
    if anchor["tenant"] != tenant:
        return "WrongTenant", anchor
    if expected is not None and anchor["_date"] != expected:
        return "DayGap", anchor
    if bytes.fromhex(anchor["prevAnchorSha256"]) != previous:
        return "PrevAnchorMismatch", anchor
    if tenant_root(anchor["employers"], anchor["audit"]).hex() != anchor["tenantRoot"]:
        return "TenantRootMismatch", anchor
    if leaves is None:
        return None, anchor
    if len(leaves) != len(anchor["employers"]):
        return "EmployerRootMismatch", anchor
    for employer in anchor["employers"]:
        if employer["employer"] not in leaves:
            return "EmployerRootMismatch", anchor
        try:
            parsed = parse_leaves_file(leaves[employer["employer"]])
        except AnchorFormatError:
            return "MalformedLeaves", anchor
        hashes = [merkle_leaf(leaf_data(leaf["employee"], leaf["seq"], bytes.fromhex(leaf["entryHash"]))) for leaf in parsed]
        if len(parsed) != employer["leafCount"] or merkle_root(hashes).hex() != employer["root"]:
            return "EmployerRootMismatch", anchor
    return None, anchor


def verify_anchors(tenant, anchors, from_date=None, previous=None, through=None):
    """(count, brokenAt, break) of a chain of anchors: each one is (bytes of anchor.json, {employer: uncompressed leaves file} or None)."""
    previous = anchor_genesis(tenant) if previous is None else previous
    expected = from_date
    count = 0
    last_day = False
    for data, leaves in anchors:
        if last_day:
            # No day follows 9999-12-31: a document after it is out of order.
            return count, datetime.date.max, "DayGap"
        reason, anchor = _anchor_break(tenant, data, leaves, expected, previous)
        if reason is not None:
            broken_at = expected if expected is not None else (anchor["_date"] if anchor is not None else None)
            return count, broken_at, reason
        previous = hashlib.sha256(data).digest()
        last_day = anchor["_date"] == datetime.date.max
        expected = None if last_day else anchor["_date"] + datetime.timedelta(days=1)
        count += 1
    if through is not None and not last_day and (expected is None or expected <= through):
        return count, expected if expected is not None else through, "DayGap"
    return count, None, None


def _stored(entry):
    return {
        "seq": entry["seq"],
        "canonical": entry["canonical"].encode("utf-8"),
        "prevHash": bytes.fromhex(entry["prevHash"]),
        "entryHash": bytes.fromhex(entry["entryHash"]),
    }


def _head(head):
    return None if head is None else {"lastSeq": head["lastSeq"], "lastEntryHash": bytes.fromhex(head["lastEntryHash"])}


def check_vectors(directory):
    spec = json.loads((directory / "chain.json").read_text(encoding="utf-8"))["spec"]
    if spec == SPEC:
        return _check_ledger_vectors(directory)
    if spec == AUDIT_SPEC:
        return _check_audit_vectors(directory)
    if spec == ANCHOR_SPEC:
        return _check_anchor_vectors(directory)
    return [f"unknown spec {spec}"]


def _check_audit_vectors(directory):
    failures = []
    chain = json.loads((directory / "chain.json").read_text(encoding="utf-8"))
    tenant = chain["tenant"]
    previous = audit_genesis(tenant)
    if previous.hex() != chain["genesis"]:
        failures.append("audit genesis")
    for entry in chain["entries"]:
        canonical = canonicalize(json.dumps(entry["entry"]).encode("utf-8"))
        stored = _stored(entry)
        computed = entry_hash(previous, canonical)
        if canonical != stored["canonical"] or stored["prevHash"] != previous or computed != stored["entryHash"]:
            failures.append(f"audit entry {entry['seq']}")
        previous = computed
    if verify_audit_chain(tenant, [_stored(entry) for entry in chain["entries"]], _head(chain["head"])) != (len(chain["entries"]), None, None):
        failures.append("audit verification")

    broken = json.loads((directory / "broken.json").read_text(encoding="utf-8"))
    for case in broken["cases"]:
        start = case.get("previousEntryHash")
        result = verify_audit_chain(
            broken["tenant"],
            [_stored(entry) for entry in case["entries"]],
            _head(case.get("head")),
            case.get("fromSeq", 1),
            None if start is None else bytes.fromhex(start),
        )
        expected = case["expected"]
        if result != (expected["count"], expected["brokenAtSeq"], expected["break"]):
            failures.append(f"audit broken {case['name']}: {result}")
    return failures


def _check_ledger_vectors(directory):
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
    if verify_chain(tenant, employee, [_stored(entry) for entry in chain["entries"]], _head(chain["head"])) != (len(chain["entries"]), None, None):
        failures.append("chain verification")

    broken = json.loads((directory / "broken.json").read_text(encoding="utf-8"))
    for case in broken["cases"]:
        start = case.get("previousEntryHash")
        result = verify_chain(
            broken["tenant"],
            broken["employee"],
            [_stored(entry) for entry in case["entries"]],
            _head(case.get("head")),
            case.get("fromSeq", 1),
            None if start is None else bytes.fromhex(start),
        )
        expected = case["expected"]
        if result != (expected["count"], expected["brokenAtSeq"], expected["break"]):
            failures.append(f"broken {case['name']}: {result}")
    return failures


def _anchor_input(item):
    leaves = item.get("leaves")
    return (
        item["anchor"].encode("utf-8"),
        None if leaves is None else {employer: text.encode("utf-8") for employer, text in leaves.items()},
    )


def _check_anchor_vectors(directory):
    failures = []
    merkle = json.loads((directory / "merkle.json").read_text(encoding="utf-8"))
    data = [bytes.fromhex(leaf) for leaf in merkle["leaves"]]
    if hashlib.sha256(b"").hexdigest() != merkle["emptyRoot"]:
        failures.append("merkle: empty root")
    for tree in merkle["trees"]:
        hashes = [merkle_leaf(item) for item in data[:tree["size"]]]
        root = merkle_root(hashes)
        if root.hex() != tree["root"]:
            failures.append(f"merkle: root of {tree['size']}")
        for index, path in enumerate(tree["paths"]):
            if [node.hex() for node in audit_path(index, hashes)] != path:
                failures.append(f"merkle: path {index} of {tree['size']}")
            if not verify_inclusion(hashes[index], index, tree["size"], [bytes.fromhex(node) for node in path], root):
                failures.append(f"merkle: proof {index} of {tree['size']}")
    for case in merkle["badProofs"]:
        proved = verify_inclusion(bytes.fromhex(case["leafHash"]), case["index"], case["treeSize"], [bytes.fromhex(node) for node in case["path"]], bytes.fromhex(case["root"]))
        if proved:
            failures.append(f"merkle: bad proof {case['name']} proves")

    chain = json.loads((directory / "chain.json").read_text(encoding="utf-8"))
    tenant = chain["tenant"]
    if anchor_genesis(tenant).hex() != chain["genesis"]:
        failures.append("anchor: genesis")
    previous = anchor_genesis(tenant)
    for day in chain["days"]:
        employers = []
        for employer in day["employers"]:
            leaves = [(leaf["employee"], leaf["seq"], bytes.fromhex(leaf["entryHash"])) for leaf in employer["leaves"]]
            element = employer_element(employer["employer"], leaves)
            if element["root"] != employer["root"] or element["leafCount"] != len(leaves):
                failures.append(f"anchor {day['date']}: root of {employer['employer']}")
            if leaves_file(leaves).decode("utf-8") != employer["leavesFile"]:
                failures.append(f"anchor {day['date']}: leaves file of {employer['employer']}")
            if hashlib.sha256(leaves_file(leaves)).hexdigest() != employer["leavesSha256"]:
                failures.append(f"anchor {day['date']}: leavesSha256 of {employer['employer']}")
            employers.append(element)
        employers.sort(key=lambda element: element["employer"])
        root = tenant_root(employers, day["audit"])
        document = {
            "v": 1, "tenant": tenant, "date": day["date"], "basis": "UTC", "prevAnchorSha256": previous.hex(), "employers": employers,
            "audit": day["audit"], "tenantRoot": root.hex(), "generatedAt": day["generatedAt"], "generator": day["generator"],
        }
        if _dumps(document).decode("utf-8") != day["anchor"]:
            failures.append(f"anchor {day['date']}: document")
        if root.hex() != day["tenantRoot"]:
            failures.append(f"anchor {day['date']}: tenantRoot")
        previous = hashlib.sha256(_dumps(document)).digest()
        if previous.hex() != day["anchorSha256"]:
            failures.append(f"anchor {day['date']}: anchorSha256")
        tenant_hashes = tenant_leaf_hashes(employers, day["audit"])
        for proof in day["proofs"]:
            employer = next(element for element in day["employers"] if element["employer"] == proof["employer"])
            ordered = sorted(employer["leaves"], key=lambda leaf: leaf["employee"])
            index = next(i for i, leaf in enumerate(ordered) if leaf["employee"] == proof["employee"])
            hashes = [merkle_leaf(leaf_data(leaf["employee"], leaf["seq"], bytes.fromhex(leaf["entryHash"]))) for leaf in ordered]
            tenant_index = next(i for i, element in enumerate(employers) if element["employer"] == proof["employer"])
            if [node.hex() for node in audit_path(index, hashes)] != proof["auditPath"]:
                failures.append(f"anchor {day['date']}: audit path of {proof['employee']}")
            if [node.hex() for node in audit_path(tenant_index, tenant_hashes)] != proof["tenantPath"]:
                failures.append(f"anchor {day['date']}: tenant path of {proof['employer']}")
            if hashes[index].hex() != proof["leafHash"] or index != proof["index"] or tenant_index != proof["tenantIndex"]:
                failures.append(f"anchor {day['date']}: leaf of {proof['employee']}")
            element = employers[tenant_index]
            if not verify_inclusion(hashes[index], index, len(hashes), [bytes.fromhex(node) for node in proof["auditPath"]], bytes.fromhex(element["root"])):
                failures.append(f"anchor {day['date']}: inclusion of {proof['employee']} in {proof['employer']}")
            if not verify_inclusion(tenant_hashes[tenant_index], tenant_index, len(tenant_hashes), [bytes.fromhex(node) for node in proof["tenantPath"]], root):
                failures.append(f"anchor {day['date']}: inclusion of {proof['employer']} in the tenant root")
    whole = verify_anchors(tenant, [_anchor_input(day) for day in chain["days"]], through=datetime.date.fromisoformat(chain["days"][-1]["date"]))
    if whole != (len(chain["days"]), None, None):
        failures.append(f"anchor chain: {whole}")

    broken = json.loads((directory / "broken.json").read_text(encoding="utf-8"))
    for case in broken["cases"]:
        from_date = None if case.get("fromDate") is None else datetime.date.fromisoformat(case["fromDate"])
        previous = None if case.get("previousAnchorSha256") is None else bytes.fromhex(case["previousAnchorSha256"])
        through = None if case.get("throughDate") is None else datetime.date.fromisoformat(case["throughDate"])
        count, broken_at, reason = verify_anchors(case.get("tenant", broken["tenant"]), [_anchor_input(item) for item in case["anchors"]], from_date, previous, through)
        expected = case["expected"]
        got = {"count": count, "brokenAt": None if broken_at is None else broken_at.isoformat(), "break": reason}
        if got != expected:
            failures.append(f"broken {case['name']}: {got} != {expected}")
    return failures


def main(arguments):
    if len(arguments) != 2 or arguments[0] != "check-vectors":
        print("usage: jornada_ledger_ref.py check-vectors <vectors/v1 | vectors/audit-v1 | vectors/anchor-v1>", file=sys.stderr)
        return 2
    directory = Path(arguments[1])
    failures = check_vectors(directory)
    for failure in failures:
        print(f"FAIL {failure}")
    spec = json.loads((directory / "chain.json").read_text(encoding="utf-8"))["spec"]
    print(f"OK: los vectores de {spec} coinciden." if not failures else f"{len(failures)} vector(es) no coinciden.")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

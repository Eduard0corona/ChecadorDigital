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

And it recomputes the evidence package of BLK-F1-030 (ADR-IMP-010): the proofs of jornada-proof/v1 over the anchors of anchor-v1, the three phases
of the reader of jornada-manifest/v1, the files of a package against its manifest and the strict reader of ledger/{employeeId}.jsonl:

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/package-v1

And the signature manifest.jws of jornada-signature/v1 (BLK-F1-030 part 30a-2, ADR-IMP-011): a JWS ES256 with the payload detached, verified with its
own ECDSA over P-256 (affine arithmetic on the constants of SEC 2), the strict base64url and the rules of the JWK Set. Before the vectors it checks
itself against the curve (G of order n) and the known answers of RFC 6979 A.2.5:

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/signature-v1

And the report of jornada-verify over a package, jornada-verify-report/v1 (BLK-F1-031 parts 31a-1 and 31a-2, ADR-IMP-012): verify_package runs
steps 1 (the files against manifest.json), 2 (manifest.jws), 3 (each chain from its genesis or its base day to its checkpoints: the leaf of each
proven day and the cutoff), 4 (each proof against the anchor of its day) and 5 (the chain of the anchors of the range) of 05 §5.7 over a ZIP, a
folder or a PackageSource, and writes the same bytes as PackageVerifierV1 but for "tool". A ZIP is read by zip_source, under the rules of PackageZip
in C# (part 31b-1, ADR-IMP-012 point 14), never by zipfile. The vectors give each report byte for byte, and are checked from memory, from a ZIP
written with zipfile and, the intact one, from a folder; the rules of the ZIP and the exit codes of the command verify are checked too:

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/verify-v1
    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py verify paquete.zip --jwks jwks.json --json

And the daily root of the platform, jornada-platform-anchor/v1 (05 §5.6, BLK-F1-031 part 31g-1, ADR-IMP-013): one leaf per tenant with an anchor that
day, {"anchorSha256","tenant"} with the tenant as a hash of its id, an RFC 6962 tree sorted by that hash, the chain of platform.json documents from
their genesis (without the number of leaves), the proof of a tenant against its document and the link of an anchor.json of a tenant to that root:

    python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/platform-anchor-v1

The names of the errors and of the breaks are those of the vectors and of the C# enums CanonicalJsonError, ChainBreak, AnchorBreak, ProofBreak,
ManifestError, FileBreak, SignatureBreak, JwksError, VerifyFindingCode, PlatformAnchorBreak and PlatformProofBreak.

-h, --help or --ayuda, alone or alone after verify, prints the usage in es-MX on standard output with exit code 0; any other command line that is not
one of the two commands prints why and the usage on standard error with exit code 2 (BLK-F1-031 part 31i). The file is the one a third party copies to
verify a package without the repository (docs/verificacion/README.md): Python 3.10 or later, standard library only.
"""

import base64
import datetime
import hashlib
import io
import json
import os
import re
import stat
import struct
import sys
import tempfile
import warnings
import zipfile
import zlib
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

PROOF_SPEC = "jornada-proof/v1"
PROOF_KEYS = sorted(["v", "tenant", "date", "employer", "leaf", "leafIndex", "leafCount", "auditPath", "employerIndex", "tenantLeafCount", "tenantPath", "anchorSha256"])

PLATFORM_SPEC = "jornada-platform-anchor/v1"
PLATFORM_KEYS = sorted(["v", "date", "basis", "prevPlatformSha256", "root", "generatedAt", "generator"])
PLATFORM_LEAF_KEYS = sorted(["tenant", "anchorSha256"])
PLATFORM_PROOF_KEYS = sorted(["v", "date", "tenant", "anchorSha256", "leafIndex", "leafCount", "auditPath", "platformSha256"])

MANIFEST_SPEC = "jornada-manifest/v1"
MANIFEST_KEYS = sorted([
    "v", "kind", "folio", "verificationCode", "tenant", "employer", "scope", "reason", "sensitive", "template", "ruleSetVersions", "generatedAt",
    "generatedBy", "generator", "cutoff", "ledger", "anchors", "files",
])
MANIFEST_EMPLOYER_KEYS = sorted(["id", "legalName", "rfc", "registrations"])
SCOPE_KEYS = sorted(["from", "to", "workSites", "employees"])
REASON_KEYS = sorted(["code", "reference"])
SENSITIVE_KEYS = sorted(["coordinates", "selfies"])
TEMPLATE_KEYS = sorted(["code", "version", "path"])
CUTOFF_KEYS = sorted(["basis", "takenAt", "chains"])
CHAIN_KEYS = sorted(["employee", "seq", "entryHash"])
LEDGER_KEYS = sorted(["employee", "segments"])
SEGMENT_KEYS = sorted(["fromSeq", "toSeq", "baseDate"])
RANGE_KEYS = sorted(["from", "to"])
FILE_KEYS = sorted(["path", "sha256", "bytes", "rows"])
VERIFICATION_CODE = re.compile(r"[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}")
RFC = re.compile("[A-Z\u00d1&]{3,4}[0-9]{6}[A-Z0-9]{3}")
REGISTRATION = re.compile(r"[A-Z0-9][0-9]{10}")
REASON_CODE = re.compile(r"[A-Za-z]{1,32}")
TEMPLATE_CODE = re.compile(r"[A-Za-z0-9][A-Za-z0-9-]{0,63}")
RULE_SET_VERSION = re.compile(r"[!-~]{1,32}")
PACKAGE_PATH = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9][A-Za-z0-9._-]*)*")
# Only A-Z fold to a-z: str.lower() and casefold() also fold letters outside ASCII (the Kelvin sign is k for them).
ASCII_FOLD = str.maketrans("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "abcdefghijklmnopqrstuvwxyz")
MAX_PATH = 200
MAX_LEGAL_NAME = 254
MAX_REFERENCE = 500
MANIFEST_PATH = "manifest.json"
SIGNATURE_PATH = "manifest.jws"
MAX_INT32 = 2**31 - 1

SIGNATURE_SPEC = "jornada-signature/v1"
# P-256 (SEC 2 §2.4.2, FIPS 186-4 D.1.2.3): y^2 = x^3 - 3x + b over GF(p), base point G of order n, cofactor 1.
P256_P = 0xFFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF
P256_B = 0x5AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B
P256_N = 0xFFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551
P256_G = (
    0x6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296,
    0x4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5,
)
KID = re.compile(r"export-signing-v[1-9][0-9]{0,8}")
BASE64URL = re.compile(r"[A-Za-z0-9_-]*")
JWK_REQUIRED = {"kty", "crv", "kid", "x", "y"}
JWK_OPTIONAL = {"alg", "use"}
# RFC 6979 appendix A.2.5 (P-256, SHA-256): the public key U and the signatures (r, s) of "sample" and "test", published values to check this verifier.
RFC6979_U = (
    0x60FED4BA255A9D31C961EB74C6356D68C049B8923B61FA6CE669622E60F29FB6,
    0x7903FE1008B8BC99A41AE9E95628BC64F2F1B20C2D7E9F5177A3C294D4462299,
)
RFC6979_SIGNATURES = {
    b"sample": (0xEFD48B2AACB6A8FD1140DD9CD45E81D69D2C877B56AAF991C34D0EA84EAF3716, 0xF7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8),
    b"test": (0xF1ABB023518351CD71D881567B1EA663ED3EFCF6C5132B354F28D3B0B7D38367, 0x019F4113742A2B14BD25926B49C649155F267E60D3814B4C0CC84250E46F0083),
}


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



def _utf16_length(text):
    return len(text.encode("utf-16-le", "surrogatepass")) // 2


def _text(value, maximum):
    """A string of 1 to maximum UTF-16 code units (the length C# and SQL Server count). The canonical form has no lone surrogate."""
    return isinstance(value, str) and 1 <= _utf16_length(value) <= maximum


def _int(value, low, high=MAX_SAFE):
    return type(value) is int and low <= value <= high


def _path(value):
    """A path of the package: ASCII segments (uppercase too, for LEEME.txt) of at most 200 characters."""
    return _matches(value, PACKAGE_PATH) and len(value) <= MAX_PATH


def _fold(path):
    return path.translate(ASCII_FOLD)


def _canonical(data):
    try:
        return canonicalize(data) == data
    except CanonicalError:
        return False


def _hashes(value):
    return isinstance(value, list) and all(_hash_text(node) for node in value)


def parse_proof(canonical):
    """The proof pruebas/{date}/{employeeId}.json of jornada-proof/v1 (BLK-F1-030, ADR-IMP-010), or None if it is not one."""
    proof = json.loads(canonical.decode("utf-8"))
    if not _keys(proof, PROOF_KEYS):
        return None
    leaf = proof["leaf"]
    ok = (
        type(proof["v"]) is int and proof["v"] == 1
        and _matches(proof["tenant"], UUID)
        and _date(proof["date"]) is not None
        and _matches(proof["employer"], UUID)
        and _keys(leaf, LEAF_KEYS) and _matches(leaf["employee"], UUID) and _int(leaf["seq"], 1) and _hash_text(leaf["entryHash"])
        and _int(proof["leafIndex"], 0, MAX_INT32) and _int(proof["leafCount"], 1, MAX_INT32) and _hashes(proof["auditPath"])
        and _int(proof["employerIndex"], 0, MAX_INT32) and _int(proof["tenantLeafCount"], 1, MAX_INT32) and _hashes(proof["tenantPath"])
        and _hash_text(proof["anchorSha256"])
    )
    return proof if ok else None


def verify_proof(proof_bytes, anchor_bytes):
    """The first break of a proof against the bytes of the anchor.json of its day, or None if it proves its leaf. The order is that of BLK-F1-030 §1."""
    if not _canonical(proof_bytes):
        return "NotCanonical"
    proof = parse_proof(proof_bytes)
    if proof is None:
        return "MalformedProof"
    if hashlib.sha256(anchor_bytes).hexdigest() != proof["anchorSha256"]:
        return "AnchorSha256Mismatch"
    if not _canonical(anchor_bytes):
        return "AnchorNotCanonical"
    try:
        anchor = parse_anchor(anchor_bytes)
    except AnchorFormatError:
        return "MalformedAnchor"
    if anchor["tenant"] != proof["tenant"]:
        return "WrongTenant"
    if anchor["date"] != proof["date"]:
        return "WrongDate"
    employers = anchor["employers"]
    if proof["employerIndex"] >= len(employers) or employers[proof["employerIndex"]]["employer"] != proof["employer"]:
        return "WrongEmployer"
    element = employers[proof["employerIndex"]]
    if element["leafCount"] != proof["leafCount"]:
        return "LeafCountMismatch"
    if proof["tenantLeafCount"] != len(employers) + 1:
        return "TenantLeafCountMismatch"
    leaf = proof["leaf"]
    leaf_hash = merkle_leaf(leaf_data(leaf["employee"], leaf["seq"], bytes.fromhex(leaf["entryHash"])))
    if not verify_inclusion(leaf_hash, proof["leafIndex"], proof["leafCount"], [bytes.fromhex(node) for node in proof["auditPath"]], bytes.fromhex(element["root"])):
        return "LeafPathMismatch"
    element_hash = merkle_leaf(_dumps(element))
    if not verify_inclusion(element_hash, proof["employerIndex"], proof["tenantLeafCount"], [bytes.fromhex(node) for node in proof["tenantPath"]], bytes.fromhex(anchor["tenantRoot"])):
        return "TenantPathMismatch"
    return None


class PlatformFormatError(ValueError):
    """Bytes that are not a document, a leaf, a leaves file or a proof of jornada-platform-anchor/v1."""


def platform_genesis():
    """The prevPlatformSha256 of the first platform.json: there is one chain per platform, so the text names no tenant (ADR-IMP-013)."""
    return hashlib.sha256(f"{PLATFORM_SPEC}|genesis".encode("utf-8")).digest()


def platform_tenant(tenant):
    """The tenant of a leaf and of a proof: the SHA-256 of the spec, "|tenant|" and the id as the lowercase UUID of anchor.json; never the id."""
    return hashlib.sha256(f"{PLATFORM_SPEC}|tenant|{tenant}".encode("utf-8")).digest()


def platform_leaf_data(tenant_hash, anchor_sha256):
    """The data of a leaf of the platform tree: the canonical form of {"anchorSha256","tenant"}, both hashes in lowercase hex."""
    return _dumps({"anchorSha256": anchor_sha256.hex(), "tenant": tenant_hash.hex()})


def _platform_ordered(leaves):
    """Leaves (tenant hash, anchorSha256) in the order of the tree: by the tenant hash, byte by byte, one per tenant."""
    ordered = sorted(leaves, key=lambda leaf: leaf[0])
    if any(len(tenant) != 32 or len(anchor) != 32 for tenant, anchor in ordered) or len({leaf[0] for leaf in ordered}) != len(ordered):
        raise ValueError("the platform has one leaf per tenant and day, with hashes of 32 bytes")
    return ordered


def platform_leaf_hashes(leaves):
    return [merkle_leaf(platform_leaf_data(*leaf)) for leaf in _platform_ordered(leaves)]


def platform_root(leaves):
    """The root of a day from its leaves in any order; SHA-256("") on a day without tenants."""
    return merkle_root(platform_leaf_hashes(leaves))


def platform_leaves_file(leaves):
    """The uncompressed leaves file of a day: the canonical form of each leaf in the order of the tree, each one ended by a line feed."""
    return b"".join(platform_leaf_data(*leaf) + b"\n" for leaf in _platform_ordered(leaves))


def parse_platform_leaf(canonical):
    try:
        leaf = json.loads(canonical.decode("utf-8"))
    except ValueError as error:
        raise PlatformFormatError("not JSON") from error
    if not (_keys(leaf, PLATFORM_LEAF_KEYS) and _hash_text(leaf["tenant"]) and _hash_text(leaf["anchorSha256"])):
        raise PlatformFormatError("not a leaf")
    return leaf


def parse_platform_leaves_file(data):
    leaves = []
    rest = data
    while rest:
        end = rest.find(b"\n")
        if end < 0:
            raise PlatformFormatError("a line without a line feed")
        line, rest = rest[:end], rest[end + 1:]
        if not _canonical(line):
            raise PlatformFormatError("a line that is not canonical")
        leaf = parse_platform_leaf(line)
        # The lowercase hex text sorts as the bytes it stands for.
        if leaves and leaves[-1]["tenant"] >= leaf["tenant"]:
            raise PlatformFormatError("leaves out of order or repeated")
        leaves.append(leaf)
    return leaves


def parse_platform(canonical):
    """The document platform.json of jornada-platform-anchor/v1, or PlatformFormatError. It carries no leafCount, nor any tenant."""
    try:
        platform = json.loads(canonical.decode("utf-8"))
    except ValueError as error:
        raise PlatformFormatError("not JSON") from error
    if not _keys(platform, PLATFORM_KEYS):
        raise PlatformFormatError("keys")
    date = _date(platform["date"])
    ok = (
        type(platform["v"]) is int and platform["v"] == 1
        and date is not None
        and platform["basis"] == "UTC"
        and _hash_text(platform["prevPlatformSha256"])
        and _hash_text(platform["root"])
        and _instant(platform["generatedAt"])
        and _matches(platform["generator"], GENERATOR)
    )
    if not ok:
        raise PlatformFormatError("document")
    platform["_date"] = date
    return platform


def _platform_break(data, leaves, expected, previous):
    if not _canonical(data):
        return "NotCanonical", None
    try:
        platform = parse_platform(data)
    except PlatformFormatError:
        return "MalformedPlatform", None
    if expected is not None and platform["_date"] != expected:
        return "DayGap", platform
    if bytes.fromhex(platform["prevPlatformSha256"]) != previous:
        return "PrevPlatformMismatch", platform
    if leaves is None:
        return None, platform
    try:
        parsed = parse_platform_leaves_file(leaves)
    except PlatformFormatError:
        return "MalformedLeaves", platform
    hashes = [merkle_leaf(platform_leaf_data(bytes.fromhex(leaf["tenant"]), bytes.fromhex(leaf["anchorSha256"]))) for leaf in parsed]
    return (None if merkle_root(hashes).hex() == platform["root"] else "RootMismatch"), platform


def verify_platforms(platforms, from_date=None, previous=None, through=None):
    """(count, brokenAt, break) of a chain of platform.json: each one is (bytes of the document, uncompressed bytes of its leaves file or None)."""
    previous = platform_genesis() if previous is None else previous
    expected = from_date
    count = 0
    last_day = False
    for data, leaves in platforms:
        if last_day:
            return count, datetime.date.max, "DayGap"
        reason, platform = _platform_break(data, leaves, expected, previous)
        if reason is not None:
            broken_at = expected if expected is not None else (platform["_date"] if platform is not None else None)
            return count, broken_at, reason
        previous = hashlib.sha256(data).digest()
        last_day = platform["_date"] == datetime.date.max
        expected = None if last_day else platform["_date"] + datetime.timedelta(days=1)
        count += 1
    if through is not None and not last_day and (expected is None or expected <= through):
        return count, expected if expected is not None else through, "DayGap"
    return count, None, None


def parse_platform_proof(canonical):
    """The proof of a tenant in the platform.json of its day, or None if it is not one. The tenant is its hash, never its id."""
    proof = json.loads(canonical.decode("utf-8"))
    if not _keys(proof, PLATFORM_PROOF_KEYS):
        return None
    ok = (
        type(proof["v"]) is int and proof["v"] == 1
        and _date(proof["date"]) is not None
        and _hash_text(proof["tenant"])
        and _hash_text(proof["anchorSha256"])
        and _int(proof["leafIndex"], 0, MAX_INT32) and _int(proof["leafCount"], 1, MAX_INT32) and _hashes(proof["auditPath"])
        and _hash_text(proof["platformSha256"])
    )
    return proof if ok else None


def _platform_proof_break(proof, platform_bytes):
    if hashlib.sha256(platform_bytes).hexdigest() != proof["platformSha256"]:
        return "PlatformSha256Mismatch"
    if not _canonical(platform_bytes):
        return "PlatformNotCanonical"
    try:
        platform = parse_platform(platform_bytes)
    except PlatformFormatError:
        return "MalformedPlatform"
    if platform["date"] != proof["date"]:
        return "WrongDate"
    # The document carries no leafCount: a path that reaches the root proves the leaf, whatever size the proof gives (ADR-IMP-013).
    leaf_hash = merkle_leaf(platform_leaf_data(bytes.fromhex(proof["tenant"]), bytes.fromhex(proof["anchorSha256"])))
    path = [bytes.fromhex(node) for node in proof["auditPath"]]
    return None if verify_inclusion(leaf_hash, proof["leafIndex"], proof["leafCount"], path, bytes.fromhex(platform["root"])) else "PathMismatch"


def verify_platform_proof(proof_bytes, platform_bytes):
    """The first break of a platform proof against the bytes of the platform.json it names, or None if it proves its leaf."""
    if not _canonical(proof_bytes):
        return "NotCanonical"
    proof = parse_platform_proof(proof_bytes)
    if proof is None:
        return "MalformedProof"
    return _platform_proof_break(proof, platform_bytes)


def verify_platform_link(anchor_bytes, tenant, proof_bytes, platform_bytes):
    """Whether the anchor.json of tenant is a leaf of the platform.json of its day: the first break, or None. The order is that of PlatformProofBreak."""
    if not _canonical(proof_bytes):
        return "NotCanonical"
    proof = parse_platform_proof(proof_bytes)
    if proof is None:
        return "MalformedProof"
    if platform_tenant(tenant).hex() != proof["tenant"]:
        return "WrongTenant"
    if hashlib.sha256(anchor_bytes).hexdigest() != proof["anchorSha256"]:
        return "AnchorSha256Mismatch"
    if not _canonical(anchor_bytes):
        return "AnchorNotCanonical"
    try:
        anchor = parse_anchor(anchor_bytes)
    except AnchorFormatError:
        return "MalformedAnchor"
    if anchor["tenant"] != tenant:
        return "AnchorWrongTenant"
    if anchor["date"] != proof["date"]:
        return "AnchorWrongDate"
    return _platform_proof_break(proof, platform_bytes)


def _ids(value):
    return isinstance(value, list) and all(_matches(item, UUID) for item in value)


def _range(value):
    return _keys(value, RANGE_KEYS) and _date(value["from"]) is not None and _date(value["to"]) is not None


def _manifest_well_formed(manifest):
    """Phase 1: each value in its form, on its own."""
    if not _keys(manifest, MANIFEST_KEYS):
        return False
    employer, scope, reason, sensitive, template, cutoff = (manifest[key] for key in ("employer", "scope", "reason", "sensitive", "template", "cutoff"))
    if not (
        type(manifest["v"]) is int and manifest["v"] == 1 and manifest["kind"] == "AuthorityExport"
        and _matches(manifest["folio"], UUID) and _matches(manifest["tenant"], UUID) and _matches(manifest["generatedBy"], UUID)
        and _matches(manifest["verificationCode"], VERIFICATION_CODE)
        and _keys(employer, MANIFEST_EMPLOYER_KEYS) and _matches(employer["id"], UUID) and _text(employer["legalName"], MAX_LEGAL_NAME)
        and _matches(employer["rfc"], RFC)
        and isinstance(employer["registrations"], list) and all(_matches(item, REGISTRATION) for item in employer["registrations"])
        and _keys(scope, SCOPE_KEYS) and _date(scope["from"]) is not None and _date(scope["to"]) is not None and _ids(scope["workSites"])
        and (scope["employees"] is None or (_ids(scope["employees"]) and len(scope["employees"]) > 0))
        and _keys(reason, REASON_KEYS) and _matches(reason["code"], REASON_CODE) and _text(reason["reference"], MAX_REFERENCE)
        and _keys(sensitive, SENSITIVE_KEYS) and type(sensitive["coordinates"]) is bool and type(sensitive["selfies"]) is bool
        and _keys(template, TEMPLATE_KEYS) and _matches(template["code"], TEMPLATE_CODE) and _int(template["version"], 1, MAX_INT32) and _path(template["path"])
        and isinstance(manifest["ruleSetVersions"], list) and all(_matches(item, RULE_SET_VERSION) for item in manifest["ruleSetVersions"])
        and _instant(manifest["generatedAt"]) and _matches(manifest["generator"], GENERATOR)
        and _keys(cutoff, CUTOFF_KEYS) and cutoff["basis"] == "ChainHeadSeq" and _instant(cutoff["takenAt"]) and isinstance(cutoff["chains"], list)
        and isinstance(manifest["ledger"], list) and isinstance(manifest["files"], list)
        and (manifest["anchors"] is None or _range(manifest["anchors"]))
    ):
        return False
    for chain in cutoff["chains"]:
        if not (_keys(chain, CHAIN_KEYS) and _matches(chain["employee"], UUID) and _int(chain["seq"], 0) and _hash_text(chain["entryHash"])):
            return False
    for chain in manifest["ledger"]:
        if not (_keys(chain, LEDGER_KEYS) and _matches(chain["employee"], UUID) and isinstance(chain["segments"], list) and chain["segments"]):
            return False
        for segment in chain["segments"]:
            if not (_keys(segment, SEGMENT_KEYS) and _int(segment["fromSeq"], 1) and _int(segment["toSeq"], 1)
                    and (segment["baseDate"] is None or _date(segment["baseDate"]) is not None)):
                return False
    for item in manifest["files"]:
        if not (_keys(item, FILE_KEYS) and _path(item["path"]) and _fold(item["path"]) not in (MANIFEST_PATH, SIGNATURE_PATH) and _hash_text(item["sha256"])
                and _int(item["bytes"], 0) and (item["rows"] is None or _int(item["rows"], 0))):
            return False
    return True


def _ascending(items, key=lambda item: item):
    """Strictly ascending: sorted without repeating an item. The texts compared here are ASCII, where str order is the ordinal order of C#."""
    return all(key(items[index - 1]) < key(items[index]) for index in range(1, len(items)))


def _manifest_sorted(manifest):
    """Phase 2: each list in its order, without repeating an item."""
    employee = lambda item: item["employee"]  # noqa: E731
    if not (
        _ascending(manifest["employer"]["registrations"]) and _ascending(manifest["ruleSetVersions"])
        and _ascending(manifest["scope"]["workSites"]) and (manifest["scope"]["employees"] is None or _ascending(manifest["scope"]["employees"]))
        and _ascending(manifest["cutoff"]["chains"], employee) and _ascending(manifest["ledger"], employee)
        and _ascending(manifest["files"], lambda item: item["path"])
        # Not even in another case: a file system that ignores case would see LEEME.txt and leeme.txt as one file.
        and len({_fold(item["path"]) for item in manifest["files"]}) == len(manifest["files"])
    ):
        return False
    for chain in manifest["ledger"]:
        segments = chain["segments"]
        for index in range(1, len(segments)):
            if segments[index]["fromSeq"] <= segments[index - 1]["fromSeq"] or segments[index]["fromSeq"] <= segments[index - 1]["toSeq"]:
                return False
    return True


def _manifest_consistent(manifest):
    """Phase 3: the values that must agree with each other."""
    if _date(manifest["scope"]["from"]) > _date(manifest["scope"]["to"]):
        return False
    anchors = manifest["anchors"]
    if anchors is not None and _date(anchors["from"]) > _date(anchors["to"]):
        return False
    heads = {chain["employee"]: chain["seq"] for chain in manifest["cutoff"]["chains"]}
    for chain in manifest["ledger"]:
        if chain["employee"] not in heads:
            return False
        for segment in chain["segments"]:
            if segment["toSeq"] < segment["fromSeq"] or (segment["fromSeq"] == 1) != (segment["baseDate"] is None) or segment["toSeq"] > heads[chain["employee"]]:
                return False
    for item in manifest["files"]:
        if item["path"].endswith((".csv", ".jsonl")) != (item["rows"] is not None):
            return False
    return True


def read_manifest(data):
    """(manifest, None) for the bytes of a manifest.json of jornada-manifest/v1, or (None, the first phase that refuses them)."""
    if not _canonical(data):
        return None, "NotCanonical"
    manifest = json.loads(data.decode("utf-8"))
    if not _manifest_well_formed(manifest):
        return None, "Malformed"
    if not _manifest_sorted(manifest):
        return None, "NotSorted"
    if not _manifest_consistent(manifest):
        return None, "Inconsistent"
    return manifest, None


def _utf16_order(path):
    # C# compares strings by UTF-16 code units (string.CompareOrdinal); Python by code points, which differ above U+FFFF.
    return path.encode("utf-16-be", "surrogatepass")


def verify_files(manifest, entries):
    """(count, path, break) of the entries (path, bytes) of a package against its manifest: the first path, in ordinal order of UTF-16 code units over
    both lists, that is missing, extra (or present twice), or of another size or SHA-256. manifest.json and manifest.jws are not compared, once."""
    listed = {item["path"]: item for item in manifest["files"]}
    copies = {}
    contents = {}
    for path, content in entries:
        copies[path] = copies.get(path, 0) + 1
        contents.setdefault(path, content)
    count = 0
    for path in sorted(set(listed) | set(copies), key=_utf16_order):
        present = copies.get(path, 0)
        if path not in listed:
            if present > 1 or path not in (MANIFEST_PATH, SIGNATURE_PATH):
                return count, path, "ExtraFile"
            continue
        if present == 0:
            return count, path, "MissingFile"
        if present > 1:
            return count, path, "ExtraFile"
        if len(contents[path]) != listed[path]["bytes"]:
            return count, path, "SizeMismatch"
        if hashlib.sha256(contents[path]).hexdigest() != listed[path]["sha256"]:
            return count, path, "Sha256Mismatch"
        count += 1
    return count, None, None


class _LinesError(ValueError):
    """A ledger file that is not lines of canonical entries."""


def _ledger_lines(data):
    """The lines of parse_ledger_lines one at a time, without a list of them (as PackageV1.ReadLedgerLines); _LinesError when the enumeration reaches
    one that parse_ledger_lines refuses."""
    start = 0
    while start < len(data):
        end = data.find(b"\n", start)
        if end < 0:
            raise _LinesError("a line without its line feed")
        line = data[start:end]
        if not line or not _canonical(line):
            raise _LinesError("a line that is not the canonical form of an entry")
        yield line
        start = end + 1


def parse_ledger_lines(data):
    """The lines of ledger/{employeeId}.jsonl: each one the canonical bytes of an entry, ended by a line feed, never empty; None if it is not that."""
    try:
        return list(_ledger_lines(data))
    except _LinesError:
        return None


def _count_lines(data):
    """The number of lines of a ledger file, or -1 when parse_ledger_lines refuses it; without a list of them."""
    try:
        return sum(1 for _ in _ledger_lines(data))
    except _LinesError:
        return -1


def _base64url(text):
    return base64.urlsafe_b64decode(text + "=" * (-len(text) % 4))


def _strict_base64url(text):
    """The bytes of strict base64url (RFC 4648 §5 without padding), or None: only A-Z a-z 0-9 - _, never 4k+1 characters, and the bits beyond the
    bytes zero, which is to say that encoding the bytes again gives the same text (one text per bytes)."""
    if not isinstance(text, str) or BASE64URL.fullmatch(text) is None or len(text) % 4 == 1:
        return None
    data = _base64url(text)
    return data if base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii") == text else None


def _p256_on_curve(point):
    """Whether a point (x, y) is on P-256 with both coordinates reduced. An affine point on the curve is never the point at infinity, and with
    cofactor 1 it is in the group of order n."""
    x, y = point
    return 0 <= x < P256_P and 0 <= y < P256_P and (y * y - (x * x * x - 3 * x + P256_B)) % P256_P == 0


def _p256_add(left, right):
    """The sum of two points of P-256 in affine coordinates; None is the point at infinity."""
    if left is None:
        return right
    if right is None:
        return left
    if left[0] == right[0]:
        if (left[1] + right[1]) % P256_P == 0:
            return None
        slope = (3 * left[0] * left[0] - 3) * pow(2 * left[1], -1, P256_P) % P256_P
    else:
        slope = (right[1] - left[1]) * pow(right[0] - left[0], -1, P256_P) % P256_P
    x = (slope * slope - left[0] - right[0]) % P256_P
    return x, (slope * (left[0] - x) - left[1]) % P256_P


def _p256_multiply(scalar, point):
    result = None
    for bit in bin(scalar)[2:] if scalar > 0 else "":
        result = _p256_add(result, result)
        if bit == "1":
            result = _p256_add(result, point)
    return result


def ecdsa_p256_verify(public_key, message, r, s):
    """ECDSA over P-256 with SHA-256 (FIPS 186-4 §6.4.2) of a message, with r and s already in [1, n-1]. Both a low and a high s verify."""
    e = int.from_bytes(hashlib.sha256(message).digest(), "big")
    w = pow(s, -1, P256_N)
    point = _p256_add(_p256_multiply(e * w % P256_N, P256_G), _p256_multiply(r * w % P256_N, public_key))
    return point is not None and point[0] % P256_N == r


def _jwk_key(entry):
    """The point of an entry of a JWK Set that is exactly a key of jornada-signature/v1, or None: kid export-signing-v{n}; members kty, crv, kid, x
    and y, plus alg and use if present, and no other; kty EC, crv P-256, alg ES256, use sig; x and y strict base64url of 32 bytes, below p and on
    the curve."""
    if not JWK_REQUIRED <= set(entry) <= JWK_REQUIRED | JWK_OPTIONAL:
        return None
    if not (_matches(entry["kid"], KID) and entry["kty"] == "EC" and entry["crv"] == "P-256"
            and entry.get("alg", "ES256") == "ES256" and entry.get("use", "sig") == "sig"):
        return None
    x, y = _strict_base64url(entry["x"]), _strict_base64url(entry["y"])
    if x is None or y is None or len(x) != 32 or len(y) != 32:
        return None
    point = (int.from_bytes(x, "big"), int.from_bytes(y, "big"))
    return point if _p256_on_curve(point) else None


def read_jwks(data):
    """({"kids": [...], "keys": {kid: point}}, None) for the bytes of a JWK Set, or (None, the error): InvalidJson (not JSON under the restrictions
    of the canonical form, with any whitespace and order), Malformed (not an object whose keys is an array of objects; other members are ignored)
    or DuplicateKid (two entries with the same kid, whatever they are). An entry without a kid that is a string is ignored; one with a kid is listed
    in kids, and is a key only if _jwk_key says so."""
    try:
        canonicalize(data)
    except CanonicalError:
        return None, "InvalidJson"
    value = json.loads(data.decode("utf-8"))
    if not (isinstance(value, dict) and isinstance(value.get("keys"), list) and all(isinstance(entry, dict) for entry in value["keys"])):
        return None, "Malformed"
    kids, keys = [], {}
    for entry in value["keys"]:
        kid = entry.get("kid")
        if not isinstance(kid, str):
            continue
        if kid in kids:
            return None, "DuplicateKid"
        kids.append(kid)
        point = _jwk_key(entry)
        if point is not None:
            keys[kid] = point
    return {"kids": sorted(kids, key=_utf16_order), "keys": keys}, None


def verify_signature(jws, manifest, jwks):
    """(break, kid) of the bytes of manifest.jws against the bytes of manifest.json and a JWK Set of read_jwks: break None if the key of the kid
    signed them, and kid None until the header is of the profile. The order is that of BLK-F1-030 §2."""
    try:
        parts = jws.decode("ascii").split(".")
    except UnicodeDecodeError:
        return "MalformedJws", None
    if len(parts) != 3 or parts[1] != "":
        return "MalformedJws", None
    header, signature = _strict_base64url(parts[0]), _strict_base64url(parts[2])
    if header is None or signature is None:
        return "MalformedJws", None
    if not _canonical(header):
        return "NotCanonicalHeader", None
    fields = json.loads(header.decode("utf-8"))
    if not (isinstance(fields, dict) and sorted(fields) == ["alg", "kid"] and fields["alg"] == "ES256" and _matches(fields["kid"], KID)):
        return "UnsupportedHeader", None
    kid = fields["kid"]
    r, s = int.from_bytes(signature[:32], "big"), int.from_bytes(signature[32:], "big")
    if len(signature) != 64 or not (1 <= r < P256_N and 1 <= s < P256_N):
        return "MalformedSignature", kid
    if kid not in jwks["kids"]:
        return "UnknownKid", kid
    if kid not in jwks["keys"]:
        return "MalformedKey", kid
    # The signing input of RFC 7515 §5.1: the header as it came (strict base64url has one text), a dot and the manifest in base64url.
    signing_input = parts[0].encode("ascii") + b"." + base64.urlsafe_b64encode(manifest).rstrip(b"=")
    return (None if ecdsa_p256_verify(jwks["keys"][kid], signing_input, r, s) else "BadSignature"), kid


# --- jornada-verify-report/v1 (BLK-F1-031 part 31a-1, ADR-IMP-012) ----------------------------------------------------------------------------------

VERIFY_SPEC = "jornada-verify-report/v1"
VERIFY_TOOL = "jornada_ledger_ref.py"
TOOL = re.compile(r"[!-~]{1,128}")
MAX_FINDINGS = 1000
MAX_ENTRY_BYTES = 256 * 1024 * 1024
STEP_NAMES = ["files", "signature", "chains", "proofs", "anchors", "data"]
# The codes of the findings, in the order of VerifyFindingCode: on the same path, step 1 sorts its findings by it.
FINDING_CODES = [
    "MissingManifest", "DuplicateEntry", "CaseCollision", "UnreadableEntry", "TooLarge",
    "ManifestNotCanonical", "ManifestMalformed", "ManifestNotSorted", "ManifestInconsistent",
    "MissingFile", "ExtraFile", "SizeMismatch", "Sha256Mismatch", "MalformedLines", "RowsMismatch",
    "TemplateNotListed", "LedgerNotListed", "BaseProofNotListed", "AnchorNotListed",
    "MissingSignature", "MalformedJws", "NotCanonicalHeader", "UnsupportedHeader", "MalformedSignature", "UnknownKid", "MalformedKey", "BadSignature",
    "UnexpectedFile", "MissingEntries", "ExtraEntries", "MalformedEntry", "WrongChain", "SeqMismatch", "MissingBase", "BaseNotLeaf", "LeafMismatch",
    "CutoffMismatch", "ProofNotCanonical", "MalformedProof", "WrongEmployee", "MissingAnchor", "AnchorSha256Mismatch", "AnchorNotCanonical",
    "MalformedAnchor", "WrongTenant", "WrongDate", "WrongEmployer", "LeafCountMismatch", "TenantLeafCountMismatch", "LeafPathMismatch",
    "TenantPathMismatch", "DayGap", "PrevAnchorMismatch", "TenantRootMismatch",
]
CODE_RANK = {code: rank for rank, code in enumerate(FINDING_CODES)}
VERIFY_REASONS = ["NoKeys", "NoManifest", "UnsupportedVersion", "NotImplemented", "NoAnchors"]
# The paths of a proof and of an anchor, as PackageV1.ProofPath and PackageV1.AnchorPath write them.
PROOF_PATH = re.compile(r"pruebas/([0-9]{4}-[0-9]{2}-[0-9]{2})/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.json")
ANCHOR_PATH = re.compile(r"anclajes/([0-9]{4}-[0-9]{2}-[0-9]{2})\.json")


class ZipFormatError(ValueError):
    """Bytes that break a rule of zip_source: of the archive (zip_source raises it: not a ZIP that can be read) or of an entry (raised when the entry
    is opened or read: the finding UnreadableEntry). The InvalidDataException of PackageZip in C#."""


# What a source raises for an entry it cannot read: an I/O error, an entry that breaks a rule of zip_source (ZipFormatError) or whose Deflate data is
# damaged (zlib.error, EOFError), and what another source may raise for an encrypted entry or a compression it does not know (RuntimeError,
# NotImplementedError, zipfile.BadZipFile). Anything else is a fault of the source and propagates.
UNREADABLE = (OSError, EOFError, RuntimeError, NotImplementedError, zipfile.BadZipFile, zlib.error, ZipFormatError)


class PackageSource:
    """The entries of a package: the path of each one in the order of the entries (a repeated path is repeated), and open(index) gives a binary stream
    of its bytes. Entries of directories are left out."""

    def __init__(self, paths, opener):
        self.paths = list(paths)
        self._opener = opener

    def open(self, index):
        return self._opener(index)


# The reading of a ZIP (BLK-F1-031 part 31b-1, ADR-IMP-012 point 14): the rules of PackageZip in C#, one by one, so both see the same entries with the
# same bytes. Neither zipfile nor .NET's ZipArchive: each decides otherwise the CRC-32, an encrypted entry, the name of the local header, the
# compressions it knows and a name without the UTF-8 flag, and neither exposes what would let a caller apply the rules.
_ZIP_LOCAL, _ZIP_CENTRAL, _ZIP_END, _ZIP64_END, _ZIP64_LOCATOR = 0x04034B50, 0x02014B50, 0x06054B50, 0x06064B50, 0x07064B50
_ZIP_END_LENGTH, _ZIP64_LOCATOR_LENGTH, _ZIP64_END_LENGTH, _ZIP_CENTRAL_LENGTH, _ZIP_LOCAL_LENGTH = 22, 20, 56, 46, 30
_ZIP_ZIP64_FIELD, _ZIP_UNICODE_PATH_FIELD = 0x0001, 0x7075
_ZIP_UTF8 = 1 << 11
_ZIP_ENCRYPTED_OR_PATCHED = (1 << 0) | (1 << 5) | (1 << 6)
_ZIP_STORED, _ZIP_DEFLATED = 0, 8
_ZIP_MARKER16, _ZIP_MARKER32 = 0xFFFF, 0xFFFFFFFF
_INT_MAX, _LONG_MAX = 2**31 - 1, 2**63 - 1


def _not_zip(why):
    return ZipFormatError(f"the file is not a ZIP that can be read: {why}")


def _u16(data, at):
    return struct.unpack_from("<H", data, at)[0]


def _u32(data, at):
    return struct.unpack_from("<I", data, at)[0]


def _u64(data, at):
    return struct.unpack_from("<Q", data, at)[0]


def _read_at(handle, offset, count):
    handle.seek(offset)
    data = handle.read(count)
    if len(data) != count:
        raise EOFError("the archive ends before the bytes it was read for")
    return data


def zip_source(handle):
    """The entries of a ZIP in an open binary file that can seek (a file or io.BytesIO, which stays open while the source is used): each entry that is
    not a directory (a name ending in "/"), in the order of the central directory, under the rules of PackageZip (C#). A breach of the archive raises
    ZipFormatError here: there is no package. A breach of an entry raises ZipFormatError (or zlib.error) when it is opened or read: UnreadableEntry.

    The archive: the end record (22 bytes and its comment) ends exactly at the end of the file, the last offset with its signature and a comment
    length that reaches the end; one disk. A Zip64 locator in the 20 bytes before it points to a Zip64 record that ends exactly at the locator, and each
    value of the end record is its own or its marker; a marker without a locator is a breach. The central directory ends where the (Zip64) end record
    begins and holds exactly the records it announces; each extra field is a list of (id, size, data) that fills it exactly; the Zip64 field appears at
    most once and holds the uncompressed size, the compressed size, the offset of the local header and the disk of each value that is its marker; the
    disk of every entry is 0. The name: strict UTF-8 with bit 11 (other bytes are a breach), else code page 437.

    An entry: bits 0, 5 and 6 clear in the central directory and in the local header; stored (0) or Deflate (8), the same in the local header, and
    stored with the same compressed and uncompressed size; no Info-ZIP Unicode Path field (0x7075); its local header with its signature and exactly the
    bytes of its name, and its data ending before the central directory. Its stream gives at most the uncompressed size, and data that ends before it
    is damaged; the read after the last byte gives the end only if the data has nothing more and the CRC-32 matches, so that error comes after every
    byte was given, whatever the size of the reads. A reader that stops earlier inflates no more than it asked for."""
    length = handle.seek(0, os.SEEK_END)
    if length < _ZIP_END_LENGTH:
        raise _not_zip("it is shorter than an end of central directory record")
    tail_length = min(length, _ZIP_END_LENGTH + 0xFFFF)
    tail = _read_at(handle, length - tail_length, tail_length)
    at = tail_length - _ZIP_END_LENGTH
    while True:
        at = tail.rfind(struct.pack("<I", _ZIP_END), 0, at + 4)
        if at < 0:
            raise _not_zip("no end of central directory record ends at the end of the file")
        if _u16(tail, at + 20) == tail_length - at - _ZIP_END_LENGTH:
            break
        at -= 1
    end_offset = length - tail_length + at
    count16, size32, offset32 = _u16(tail, at + 10), _u32(tail, at + 12), _u32(tail, at + 16)
    if _u16(tail, at + 4) != 0 or _u16(tail, at + 6) != 0 or _u16(tail, at + 8) != count16:
        raise _not_zip("it spans more than one disk")
    count, size, offset, directory_end = count16, size32, offset32, end_offset
    locator = _read_at(handle, end_offset - _ZIP64_LOCATOR_LENGTH, _ZIP64_LOCATOR_LENGTH) if end_offset >= _ZIP64_LOCATOR_LENGTH else b""
    if locator and _u32(locator, 0) == _ZIP64_LOCATOR:
        record_offset = _u64(locator, 8)
        if _u32(locator, 4) != 0 or _u32(locator, 16) != 1:
            raise _not_zip("its Zip64 locator names another disk")
        if end_offset < _ZIP64_LOCATOR_LENGTH + _ZIP64_END_LENGTH or record_offset > end_offset - _ZIP64_LOCATOR_LENGTH - _ZIP64_END_LENGTH:
            raise _not_zip("its Zip64 locator points outside the file")
        record = _read_at(handle, record_offset, _ZIP64_END_LENGTH)
        if _u32(record, 0) != _ZIP64_END or _u64(record, 4) != end_offset - _ZIP64_LOCATOR_LENGTH - record_offset - 12:
            raise _not_zip("its Zip64 end of central directory record does not end at the locator")
        total, size64, offset64 = _u64(record, 32), _u64(record, 40), _u64(record, 48)
        if _u32(record, 16) != 0 or _u32(record, 20) != 0 or _u64(record, 24) != total:
            raise _not_zip("it spans more than one disk")
        if (
            (count16 != _ZIP_MARKER16 and count16 != total)
            or (size32 != _ZIP_MARKER32 and size32 != size64)
            or (offset32 != _ZIP_MARKER32 and offset32 != offset64)
        ):
            raise _not_zip("its end of central directory record and its Zip64 record disagree")
        if total > _INT_MAX or size64 > length or offset64 > length:
            raise _not_zip("its Zip64 record has values outside the file")
        count, size, offset, directory_end = total, size64, offset64, record_offset
    elif count16 == _ZIP_MARKER16 or size32 == _ZIP_MARKER32 or offset32 == _ZIP_MARKER32:
        raise _not_zip("its end of central directory record has Zip64 markers and there is no Zip64 record")
    if offset + size != directory_end or size > _INT_MAX:
        raise _not_zip("its central directory does not end where the end record begins")
    directory = _read_at(handle, offset, size)
    records, position = [], 0
    for _ in range(count):
        record, position = _zip_record(directory, position)
        records.append(record)
    if position != len(directory):
        raise _not_zip("its central directory has bytes after the records it announces")
    files = [record for record in records if not record["name"].endswith("/")]
    return PackageSource([record["name"] for record in files], lambda index: _open_zip_entry(handle, offset, files[index]))


def _zip_record(directory, position):
    if len(directory) - position < _ZIP_CENTRAL_LENGTH or _u32(directory, position) != _ZIP_CENTRAL:
        raise _not_zip("a record of its central directory is cut or has no signature")
    flags, method, crc = _u16(directory, position + 8), _u16(directory, position + 10), _u32(directory, position + 16)
    compressed, uncompressed = _u32(directory, position + 20), _u32(directory, position + 24)
    name_length, extra_length, comment_length = _u16(directory, position + 28), _u16(directory, position + 30), _u16(directory, position + 32)
    disk, local_header = _u16(directory, position + 34), _u32(directory, position + 42)
    start = position + _ZIP_CENTRAL_LENGTH
    if len(directory) - start < name_length + extra_length + comment_length:
        raise _not_zip("a record of its central directory is cut")
    raw_name = directory[start:start + name_length]
    extra = directory[start + name_length:start + name_length + extra_length]
    zip64, unicode_path, at = False, False, 0
    while at < len(extra):
        if len(extra) - at < 4 or len(extra) - at - 4 < _u16(extra, at + 2):
            raise _not_zip("an extra field of its central directory is cut")
        field, data = _u16(extra, at), extra[at + 4:at + 4 + _u16(extra, at + 2)]
        at += 4 + len(data)
        if field == _ZIP_UNICODE_PATH_FIELD:
            unicode_path = True
        elif field == _ZIP_ZIP64_FIELD:
            if zip64:
                raise _not_zip("a record of its central directory has two Zip64 fields")
            zip64, read = True, [0]

            def value(width, data=data, read=read):
                if len(data) - read[0] < width:
                    raise _not_zip("a Zip64 field lacks a value its record marks")
                found = _u64(data, read[0]) if width == 8 else _u32(data, read[0])
                read[0] += width
                if found > _LONG_MAX:
                    raise _not_zip("a Zip64 value is out of range")
                return found

            uncompressed = value(8) if uncompressed == _ZIP_MARKER32 else uncompressed
            compressed = value(8) if compressed == _ZIP_MARKER32 else compressed
            local_header = value(8) if local_header == _ZIP_MARKER32 else local_header
            disk = value(4) if disk == _ZIP_MARKER16 else disk
    if not zip64 and (_ZIP_MARKER32 in (uncompressed, compressed, local_header) or disk == _ZIP_MARKER16):
        raise _not_zip("a record of its central directory has Zip64 markers and no Zip64 field")
    if disk != 0:
        raise _not_zip("an entry is on another disk")
    try:
        name = raw_name.decode("utf-8") if flags & _ZIP_UTF8 else raw_name.decode("cp437")
    except UnicodeDecodeError:
        raise _not_zip("a name marked as UTF-8 is not UTF-8") from None
    record = {
        "name": name, "raw_name": raw_name, "flags": flags, "method": method, "crc": crc, "compressed": compressed, "size": uncompressed,
        "local_header": local_header, "unicode_path": unicode_path,
    }
    return record, start + name_length + extra_length + comment_length


def _open_zip_entry(handle, directory_offset, entry):
    if entry["flags"] & _ZIP_ENCRYPTED_OR_PATCHED:
        raise ZipFormatError("the entry is encrypted or holds patched data")
    if entry["method"] not in (_ZIP_STORED, _ZIP_DEFLATED):
        raise ZipFormatError("the entry is compressed with a method other than stored or Deflate")
    if entry["method"] == _ZIP_STORED and entry["compressed"] != entry["size"]:
        raise ZipFormatError("a stored entry has another compressed size than its size")
    if entry["unicode_path"]:
        raise ZipFormatError("the entry has an Info-ZIP Unicode Path field: a tool that honors it shows another name")
    if entry["local_header"] > directory_offset - _ZIP_LOCAL_LENGTH:
        raise ZipFormatError("the local header of the entry is not before the central directory")
    header = _read_at(handle, entry["local_header"], _ZIP_LOCAL_LENGTH)
    name_length = _u16(header, 26)
    data_offset = entry["local_header"] + _ZIP_LOCAL_LENGTH + name_length + _u16(header, 28)
    if _u32(header, 0) != _ZIP_LOCAL or _u16(header, 6) & _ZIP_ENCRYPTED_OR_PATCHED or _u16(header, 8) != entry["method"]:
        raise ZipFormatError("the local header of the entry is not the one of its central directory record")
    if data_offset > directory_offset or entry["compressed"] > directory_offset - data_offset:
        raise ZipFormatError("the data of the entry does not end before the central directory")
    if _read_at(handle, entry["local_header"] + _ZIP_LOCAL_LENGTH, name_length) != entry["raw_name"]:
        raise ZipFormatError("the local header of the entry has another name than its central directory record")
    data = _ZipData(handle, data_offset, entry["compressed"], entry["method"] == _ZIP_DEFLATED)
    return _ZipEntry(data, entry["size"], entry["crc"])


class _ZipData:
    """The data of an entry: a window of the archive, read at its own offset, and inflated (raw Deflate) at most to what each read asks for."""

    def __init__(self, handle, offset, length, deflated):
        self._handle, self._offset, self._left = handle, offset, length
        self._inflater = zlib.decompressobj(-15) if deflated else None

    def _window(self, count):
        count = min(count, self._left)
        if count <= 0:
            return b""
        self._handle.seek(self._offset)
        data = self._handle.read(count)
        if not data:
            raise EOFError("the archive ends inside the data of an entry")
        self._offset += len(data)
        self._left -= len(data)
        return data

    def read(self, count):
        if self._inflater is None:
            return self._window(count)
        while not self._inflater.eof:
            # The input it kept, or the next of the window; with nothing left it still gives what it holds.
            source = self._inflater.unconsumed_tail or self._window(8192)
            out = self._inflater.decompress(source, count)
            if out:
                return out
            if not source:
                return b""
        return b""


class _ZipEntry:
    """The bytes of an entry, at most its size; in the read after the last byte, nothing more and its CRC-32 (CheckedEntry in C#)."""

    def __init__(self, data, size, crc):
        self._data, self._size, self._crc, self._given, self._running, self._finished = data, size, crc, 0, 0, False

    def read(self, count):
        if self._finished or count == 0:
            return b""
        if self._given == self._size:
            # The read after the last byte: the end only with nothing more and the CRC-32 of the central directory; the error comes when every
            # byte was given, whatever the size of the reads, so both implementations count the same bytes before it.
            if self._data.read(1):
                raise ZipFormatError("the data of the entry is longer than its size")
            if self._running != self._crc:
                raise ZipFormatError("the CRC-32 of the entry is not the one of its central directory record")
            self._finished = True
            return b""
        chunk = self._data.read(min(count, self._size - self._given))
        if not chunk:
            raise ZipFormatError("the data of the entry ends before its size")
        self._running = zlib.crc32(chunk, self._running)
        self._given += len(chunk)
        return chunk

    def close(self):
        pass

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()


def _raise(error):
    raise error


def directory_source(root):
    """Every file under a folder, with its path relative to the folder joined by "/" (names decoded as UTF-8, an invalid byte as U+FFFD, as .NET
    does), in ordinal order of UTF-16 code units: hidden ones too, and anything that is not a folder (a pipe, a socket, a device is opened as a file).
    A symbolic link, to a file or to a folder, is never followed: it is an entry that cannot be read. A folder that cannot be listed raises OSError:
    there is no package (PackageSource.FromDirectory in C#)."""
    base = os.fsencode(root)
    found = []
    for folder, folders, names in os.walk(base, followlinks=False, onerror=_raise):
        for name in names + [name for name in folders if os.path.islink(os.path.join(folder, name))]:
            full = os.path.join(folder, name)
            relative = os.path.relpath(full, base).replace(os.sep.encode("ascii"), b"/")
            found.append((relative.decode("utf-8", "replace"), full))
    found.sort(key=lambda item: _utf16_order(item[0]))

    def opener(index):
        full = found[index][1]
        if os.path.islink(full):
            raise OSError(f"{found[index][0]} is a symbolic link")
        return open(full, "rb")

    return PackageSource([path for path, _ in found], opener)


def _printable(path):
    """A path as a report writes it: a lone surrogate as U+FFFD, a pair of surrogates as the character they make (the UTF-16 text of .NET)."""
    return path.encode("utf-16-le", "surrogatepass").decode("utf-16-le", "replace")


def _finding(code, path, expected=None, actual=None):
    finding = {"code": code, "path": _printable(path)}
    if code == "RowsMismatch":
        finding["expected"], finding["actual"] = expected, actual
    return finding


def _step(number, findings, uncounted=0, reason=None):
    distinct = {}
    for finding in findings:
        distinct.setdefault(_dumps(finding), finding)
    ordered = sorted(distinct.values(), key=lambda finding: (_utf16_order(finding["path"]), CODE_RANK[finding["code"]]))
    listed = ordered[:MAX_FINDINGS]
    omitted = len(ordered) - len(listed) + uncounted
    status = "failed" if listed else ("notEvaluated" if reason is not None else "passed")
    return {
        "step": number, "name": STEP_NAMES[number - 1], "status": status, "reason": reason if status == "notEvaluated" else None,
        "findings": listed, "omitted": omitted,
    }


def _read_whole(source, index, limit, item=None):
    """(bytes, problem, break, unreadable) of an entry read once (as ReadWhole in PackageVerifierV1.cs): its whole bytes up to limit, or None and
    "UnreadableEntry" | "TooLarge"; and, for a file the manifest lists (item), its comparison of step 1 in the same reading, up to one byte past its
    size: its break and whether it could not be read. The stream is read as far as the farther of the two needs, and a failure spoils only the
    readings that had not ended. A source that gives None for an entry cannot read it, as in C#."""
    whole = limit + 1
    compare = 0 if item is None else item["bytes"] + 1
    end = max(whole, compare)
    digest, data, position, too_large = hashlib.sha256(), bytearray(), 0, False
    try:
        opened = source.open(index)
        if opened is None:
            return None, "UnreadableEntry", None, item is not None
        with opened as stream:
            while position < end:
                chunk = stream.read(min(65536, end - position))
                if not chunk:
                    break
                if not too_large and position + len(chunk) >= whole:
                    too_large, data = True, bytearray()  # Larger than the limit: its bytes are not kept, while step 1 may still read on.
                elif not too_large:
                    data += chunk
                if position < compare:
                    digest.update(chunk[:compare - position])
                position += len(chunk)
    except UNREADABLE:
        # Step 1 had ended when the stream failed past the listed size plus one byte: its comparison stands (SizeMismatch), as _compare_entry would
        # judge the same file outside ledger/. Only a failure inside that window makes step 1 unreadable too.
        problem = "TooLarge" if too_large else "UnreadableEntry"
        if item is not None and position >= compare:
            return None, problem, _mismatch(item, position, compare, digest), False
        return None, problem, None, item is not None
    mismatch = None if item is None else _mismatch(item, position, compare, digest)
    return (None, "TooLarge", mismatch, False) if too_large else (bytes(data), None, mismatch, False)


def _mismatch(item, position, compare, digest):
    """The comparison of step 1 of a listed file read up to position, of which the first compare bytes (its listed size plus one) were hashed."""
    return ("SizeMismatch" if min(position, compare) != item["bytes"]
            else "Sha256Mismatch" if digest.hexdigest() != item["sha256"] else None)


def _read_entry(source, index, limit):
    """(bytes, None) of a whole entry up to limit bytes, or (None, "UnreadableEntry" | "TooLarge")."""
    data, problem, _, _ = _read_whole(source, index, limit)
    return data, problem


def _compare_entry(source, index, item, keep):
    """(break, unreadable, bytes) of a listed file against its entry of the manifest: read up to one byte past its size, never further."""
    limit = item["bytes"] + 1
    digest, length, kept = hashlib.sha256(), 0, bytearray() if keep else None
    try:
        opened = source.open(index)
        if opened is None:
            return None, True, None
        with opened as stream:
            while length < limit:
                chunk = stream.read(min(65536, limit - length))
                if not chunk:
                    break
                digest.update(chunk)
                length += len(chunk)
                if kept is not None:
                    kept += chunk
    except UNREADABLE:
        return None, True, None
    if length != item["bytes"]:
        return "SizeMismatch", False, None
    if digest.hexdigest() != item["sha256"]:
        return "Sha256Mismatch", False, None
    return None, False, None if kept is None else bytes(kept)


def _other_version(data):
    """Canonical JSON (already checked) whose root is an object with an integer v other than 1: a manifest of a version not known here."""
    value = json.loads(data.decode("utf-8"))
    return isinstance(value, dict) and type(value.get("v")) is int and value["v"] != 1


def _references(manifest, findings):
    """The files the manifest refers to and must list (ADR-IMP-010 §10); gives how many days without their anchor it counted beyond MAX_FINDINGS."""
    listed = {item["path"] for item in manifest["files"]}
    if manifest["template"]["path"] not in listed:
        findings.append(_finding("TemplateNotListed", manifest["template"]["path"]))
    for chain in manifest["ledger"]:
        ledger = f"ledger/{chain['employee']}.jsonl"
        if ledger not in listed:
            findings.append(_finding("LedgerNotListed", ledger))
        for segment in chain["segments"]:
            proof = f"pruebas/{segment['baseDate']}/{chain['employee']}.json"
            if segment["baseDate"] is not None and proof not in listed:
                findings.append(_finding("BaseProofNotListed", proof))
    uncounted, kept = 0, 0
    if manifest["anchors"] is not None:
        day, last = _date(manifest["anchors"]["from"]), _date(manifest["anchors"]["to"])
        while True:
            anchor = f"anclajes/{day.isoformat()}.json"
            if anchor not in listed:
                if kept < MAX_FINDINGS:
                    findings.append(_finding("AnchorNotListed", anchor))
                    kept += 1
                else:
                    uncounted += 1
            if day == last:
                break
            day += datetime.timedelta(days=1)
    return uncounted


def _signature_step(source, copies, indexes, manifest_bytes, jwks, limit):
    """(step 2, kid): the form of manifest.jws first (even without keys or manifest), then the manifest, then the keys, then the signature."""
    def failed(code):
        return _step(2, [_finding(code, SIGNATURE_PATH)])

    count = copies.get(SIGNATURE_PATH, 0)
    if count == 0:
        return failed("MissingSignature"), None
    if count > 1:
        return failed("DuplicateEntry"), None
    jws, problem = _read_entry(source, indexes[SIGNATURE_PATH], limit)
    if jws is None:
        return failed(problem), None
    reason, kid = verify_signature(jws, b"", {"kids": [], "keys": {}})
    if reason != "UnknownKid":
        return failed(reason), kid
    if manifest_bytes is None:
        return _step(2, [], reason="NoManifest"), kid
    if jwks is None or not jwks["kids"]:
        return _step(2, [], reason="NoKeys"), kid
    reason, kid = verify_signature(jws, manifest_bytes, jwks)
    return (failed(reason) if reason is not None else _step(2, [])), kid


def _first_break(steps):
    for step in steps:
        if step["status"] == "failed" and step["findings"]:
            return dict(step["findings"][0], step=step["step"])
    return None


def _break_of_chains(steps):
    """chainBreak: the first finding of step 3 that names a worker (the break of a chain); when step 3 lists none, its first finding or, if it did not
    fail, the first finding of step 4 (as VerifyReportV1.ChainBreak)."""
    for finding in steps[2]["findings"]:
        if "employee" in finding:
            return dict(finding, step=3)
    return _first_break(steps[2:4])


def _check_rows(path, item, lines):
    """The lines of a .jsonl that matches against its rows: TooLarge when its bytes are not at hand (None), MalformedLines when the strict reader
    refuses them (-1), RowsMismatch when they are another number."""
    if lines is None:
        return [_finding("TooLarge", path)]
    if lines < 0:
        return [_finding("MalformedLines", path)]
    if lines != item["rows"]:
        return [_finding("RowsMismatch", path, item["rows"], lines)]
    return []


def verify_package(package, jwks=None, tool=VERIFY_TOOL, max_entry_bytes=MAX_ENTRY_BYTES):
    """The report of jornada-verify-report/v1 (a dict; report_bytes gives its canonical bytes) of a package: a PackageSource, a folder or a ZIP file.
    jwks is what read_jwks gives, or None. Steps 1 to 5 run today; 6 is not evaluated (NotImplemented) until 31c-2, and like any step not evaluated it
    makes the verdict Incomplete: no package is Intact until the six steps exist."""
    if not (isinstance(tool, str) and TOOL.fullmatch(tool)) or type(max_entry_bytes) is not int or not 0 <= max_entry_bytes <= MAX_SAFE:
        raise ValueError("the tool is printable ASCII without spaces, of 1 to 128 characters, and the limit 0 or more bytes")
    if isinstance(package, PackageSource):
        return _Run(package, max_entry_bytes).verify(jwks, tool)
    if os.path.isdir(package):
        return _Run(directory_source(package), max_entry_bytes).verify(jwks, tool)
    with open(package, "rb") as handle:
        return _Run(zip_source(handle), max_entry_bytes).verify(jwks, tool)


def _ledger_path(employee):
    return f"ledger/{employee}.jsonl"


def _proof_path(day, employee):
    return f"pruebas/{day}/{employee}.json"


def _anchor_path(day):
    return f"anclajes/{day.isoformat()}.json"


def _proof_of_path(path):
    """(day, employee) of pruebas/{yyyy-MM-dd}/{employeeId}.json, or None for any other path."""
    match = PROOF_PATH.fullmatch(path)
    day = None if match is None else _date(match.group(1))
    return None if day is None else (day, match.group(2))


def _anchor_of_path(path):
    """The day of anclajes/{yyyy-MM-dd}.json, or None for any other path."""
    match = ANCHOR_PATH.fullmatch(path)
    return None if match is None else _date(match.group(1))


def _in_range(span, day):
    return span is not None and _date(span["from"]) <= day <= _date(span["to"])


def _chain_break(code, employee, seq, from_seq):
    """A break of a chain: where it is detected (seq) and the first seq after the last checkpoint that matched (fromSeq)."""
    return {"code": code, "path": _ledger_path(employee), "employee": employee, "seq": seq, "fromSeq": from_seq}


class _AnchorChain:
    """Step 5 one document at a time (as AnchorChain in PackageVerifierV1.cs): the chain of the anchors of the range from the prevAnchorSha256 of its
    first document (the start, accepted as it is), to its first break. Of each document only its SHA-256 is kept."""

    def __init__(self, tenant, span):
        self.tenant, self.span, self.first, self.last = tenant, span, _date(span["from"]), _date(span["to"])
        self.previous, self.start, self.broken, self.done = bytes(32), None, None, False

    def link(self, day, data, problem):
        if data is None:
            # The chain ends before the range: a document missing is a DayGap there, one repeated, unreadable or too large is its own finding there.
            self._stop("DayGap" if problem == "MissingFile" else problem, day)
            return
        if day == self.first and _canonical(data):
            try:
                self.previous = bytes.fromhex(parse_anchor(data)["prevAnchorSha256"])
                self.start = {"date": self.span["from"], "prevAnchorSha256": self.previous.hex()}
            except AnchorFormatError:
                pass  # The chain breaks at its first document (MalformedAnchor), before any link is compared.
        _, broken_at, reason = verify_anchors(self.tenant, [(data, None)], day, self.previous)
        if reason is not None:
            self._stop("AnchorNotCanonical" if reason == "NotCanonical" else reason, broken_at or day)
            return
        self.previous = hashlib.sha256(data).digest()
        self.done = day == self.last

    def _stop(self, code, day):
        self.broken, self.done = _finding(code, _anchor_path(day)), True


class _Run:
    """One verification (as Run in PackageVerifierV1.cs). Each entry steps 3 to 5 use is read whole once, step 1 compares it in that reading, and its
    bytes are dropped once used: the anchors of the range by day, each one with the proofs of its day; then the file of each chain; then every other
    file, hashed as it is read. Of a proof only its leaf is kept, for step 3."""

    def __init__(self, source, limit):
        self.source, self.limit = source, limit
        self.copies, self.indexes = {}, {}
        self.files, self.listed, self.compared, self.leaves = [], {}, set(), {}
        for index, path in enumerate(source.paths):
            self.copies[path] = self.copies.get(path, 0) + 1
            self.indexes.setdefault(path, index)

    def load(self, path):
        """(bytes, problem, lines) of the whole entry of a path, read once: problem is MissingFile, DuplicateEntry, UnreadableEntry or TooLarge when
        the bytes are not at hand. When the manifest lists it, step 1 compares it in the same reading and, for a .jsonl with rows, counts its lines."""
        count = self.copies.get(path, 0)
        if count == 0:
            return None, "MissingFile", None
        if count > 1:
            return None, "DuplicateEntry", None
        item = self.listed.get(path)
        data, problem, mismatch, unreadable = _read_whole(self.source, self.indexes[path], self.limit, item)
        if item is None:
            return data, problem, None
        self.compared.add(path)
        if unreadable:  # Not read up to its listed size plus one; a failure after that is the SizeMismatch of the comparison.
            self.files.append(_finding("UnreadableEntry", path))
        elif mismatch is not None:
            self.files.append(_finding(mismatch, path))
        elif item["rows"] is not None and path.endswith(".jsonl"):
            lines = None if data is None else _count_lines(data)
            self.files += _check_rows(path, item, lines)
            return data, problem, lines
        return data, problem, None

    def verify(self, jwks, tool):
        copies, findings = self.copies, self.files
        findings += [_finding("DuplicateEntry", path) for path, count in copies.items() if count > 1]
        folded = {}
        for path in copies:
            folded.setdefault(_fold(path), []).append(path)
        findings += [_finding("CaseCollision", path) for group in folded.values() if len(group) > 1 for path in group]

        manifest, other_version, manifest_sha256, signature, kid = self._head(jwks)
        uncounted, anchor_start = 0, None
        if manifest is not None:
            self.listed = {item["path"]: item for item in manifest["files"]}
            # Each entry steps 3 to 5 use is read once, and step 1 compares it in that reading: the anchors by day with the proofs of each day, then
            # the chains. Then every other file.
            proof_files = self._proof_files(manifest)
            proofs, anchors, anchor_start = self._proofs_and_anchors(manifest, proof_files)
            chains = self._chains(manifest, proof_files)
            self._compare_files(manifest)
            uncounted = _references(manifest, findings)
            checks = [_step(3, chains), _step(4, proofs), _step(5, anchors, reason="NoAnchors" if manifest["anchors"] is None else None)]
        else:
            reason = "UnsupportedVersion" if other_version else "NoManifest"
            checks = [_step(number, [], reason=reason) for number in range(3, 6)]
        steps = [_step(1, findings, uncounted, "UnsupportedVersion" if other_version else None), signature] + checks
        steps.append(_step(6, [], reason="NotImplemented"))
        if any(step["status"] == "failed" for step in steps):
            verdict = "Mismatch"
        elif any(step["status"] == "notEvaluated" for step in steps):
            verdict = "Incomplete"
        else:
            verdict = "Intact"
        return {
            "spec": VERIFY_SPEC,
            "tool": tool,
            "verdict": verdict,
            "package": {
                "folio": None if manifest is None else manifest["folio"],
                "verificationCode": None if manifest is None else manifest["verificationCode"],
                "manifestSha256": manifest_sha256,
                "kid": kid,
            },
            "anchorStart": anchor_start,
            "firstBreak": _first_break(steps),
            "chainBreak": _break_of_chains(steps),
            "steps": steps,
        }

    def _head(self, jwks):
        """manifest.json and step 2: (the manifest of version 1, whether it is of another version, the SHA-256 of its bytes in hex, step 2, kid). Its
        bytes are not kept past here."""
        source, copies, indexes, limit, findings = self.source, self.copies, self.indexes, self.limit, self.files
        manifest_bytes, manifest, other_version = None, None, False
        if MANIFEST_PATH not in copies:
            findings.append(_finding("MissingManifest", MANIFEST_PATH))
        elif copies[MANIFEST_PATH] == 1:
            manifest_bytes, problem = _read_entry(source, indexes[MANIFEST_PATH], limit)
            if manifest_bytes is None:
                findings.append(_finding(problem, MANIFEST_PATH))
            else:
                manifest, error = read_manifest(manifest_bytes)
                if error == "Malformed" and _other_version(manifest_bytes):
                    other_version = True
                elif error is not None:
                    findings.append(_finding("Manifest" + error, MANIFEST_PATH))
        signature, kid = _signature_step(source, copies, indexes, manifest_bytes, jwks, limit)
        digest = None if manifest_bytes is None else hashlib.sha256(manifest_bytes).hexdigest()
        return manifest, other_version, digest, signature, kid

    @staticmethod
    def _proof_files(manifest):
        """(path, day, employee) of each proof of step 4, by path: each one listed under pruebas/ with the path of a day and an employee, and the
        proof of each baseDate, listed or not."""
        found = {}
        for item in manifest["files"]:
            parsed = _proof_of_path(item["path"])
            if parsed is not None:
                found.setdefault(item["path"], (item["path"], parsed[0], parsed[1]))
        for chain in manifest["ledger"]:
            for segment in chain["segments"]:
                if segment["baseDate"] is not None:
                    path = _proof_path(segment["baseDate"], chain["employee"])
                    found.setdefault(path, (path, _date(segment["baseDate"]), chain["employee"]))
        return [found[path] for path in sorted(found, key=_utf16_order)]

    def _compare_files(self, manifest):
        """Each listed file that steps 3 to 5 did not read against the manifest, to the end: read up to one byte past its size, and kept up to the
        limit while the lines of a .jsonl are counted. A file that steps 3 to 5 read was compared in that reading."""
        copies = self.copies
        for path in sorted(set(self.listed) | set(copies), key=_utf16_order):
            count = copies.get(path, 0)
            if count > 1:
                continue
            item = self.listed.get(path)
            if item is None:
                if path not in (MANIFEST_PATH, SIGNATURE_PATH):
                    self.files.append(_finding("ExtraFile", path))
                continue
            if count == 0:
                self.files.append(_finding("MissingFile", path))
                continue
            if path in self.compared:
                continue
            lines = item["rows"] is not None and path.endswith(".jsonl")
            mismatch, unreadable, content = _compare_entry(self.source, self.indexes[path], item, lines and item["bytes"] <= self.limit)
            if unreadable:
                self.files.append(_finding("UnreadableEntry", path))
            elif mismatch is not None:
                self.files.append(_finding(mismatch, path))
            elif lines:
                self.files += _check_rows(path, item, None if content is None else _count_lines(content))

    def _proofs_and_anchors(self, manifest, proof_files):
        """(step 4, step 5, anchorStart), and the leaf of each proof for step 3: the anchors of the range by day, each one read once with the proofs of
        its day, which are checked against it before it is dropped. Step 5 links the days from the first one of the range to its first break; then
        the days it did not reach that have a proof or a listed anchor are read; a proof of a day outside the range has no anchor. Also the files
        under pruebas/ that are not the proof of a day and an employee, and those under anclajes/ outside the range."""
        span = manifest["anchors"]
        proofs = [_finding("UnexpectedFile", item["path"]) for item in manifest["files"]
                  if item["path"].startswith("pruebas/") and _proof_of_path(item["path"]) is None]
        anchors = []
        for item in manifest["files"]:
            day = _anchor_of_path(item["path"])
            if item["path"].startswith("anclajes/") and (day is None or not _in_range(span, day)):
                anchors.append(_finding("UnexpectedFile", item["path"]))
        days = {}
        for path, day, employee in proof_files:
            if _in_range(span, day):
                days.setdefault(day, []).append((path, employee))
            else:
                code = self._check_proof(manifest, path, day, employee, None)
                if code is not None:
                    proofs.append(_finding(code, path))
        if span is None:
            return proofs, anchors, None
        for item in manifest["files"]:
            day = _anchor_of_path(item["path"])
            if day is not None and _in_range(span, day):
                days.setdefault(day, [])
        chain = _AnchorChain(manifest["tenant"], span)
        day = chain.first
        while True:
            self._read_anchor(manifest, day, days.pop(day, []), proofs, chain)
            if chain.done:
                break
            day += datetime.timedelta(days=1)
        if chain.broken is not None:
            anchors.append(chain.broken)
        for day in sorted(days):
            self._read_anchor(manifest, day, days[day], proofs, None)
        return proofs, anchors, chain.start

    def _read_anchor(self, manifest, day, of_day, proofs, chain):
        """The anchor of a day, read once: step 1 compares it when the manifest lists it, the proofs of its day are checked against it, and step 5
        links it when it walks that day."""
        data, problem, _ = self.load(_anchor_path(day))
        for path, employee in of_day:
            code = self._check_proof(manifest, path, day, employee, data)
            if code is not None:
                proofs.append(_finding(code, path))
        if chain is not None:
            chain.link(day, data, problem)

    def _check_proof(self, manifest, path, day, employee, anchor):
        """A proof, read once: its first break against the bytes of the anchor of its day (None when that day is outside the range or the package does
        not hold its anchor once and readable), and its leaf, kept for step 3."""
        data, problem, _ = self.load(path)
        canonical = data is not None and _canonical(data)
        proof = parse_proof(data) if canonical else None
        self.leaves[path] = None if proof is None else proof["leaf"]
        if data is None:
            return problem
        if not canonical:
            return "ProofNotCanonical"
        if proof is None:
            return "MalformedProof"
        if proof["tenant"] != manifest["tenant"]:
            return "WrongTenant"
        if proof["date"] != day.isoformat():
            return "WrongDate"
        if proof["leaf"]["employee"] != employee:
            return "WrongEmployee"
        if anchor is None:
            return "MissingAnchor"
        reason = verify_proof(data, anchor)
        return "ProofNotCanonical" if reason == "NotCanonical" else reason

    def _chains(self, manifest, proof_files):
        """Step 3: each chain of the ledger to its first break, each one read once after the proofs; and the files under ledger/ of no chain."""
        paths = {_ledger_path(chain["employee"]) for chain in manifest["ledger"]}
        findings = [_finding("UnexpectedFile", item["path"]) for item in manifest["files"]
                    if item["path"].startswith("ledger/") and item["path"] not in paths]
        # The leaf of every proof of an employee is a checkpoint of his chain, by seq.
        checkpoints = {}
        for path, _, employee in proof_files:
            leaf = self.leaves.get(path)
            if leaf is not None and leaf["employee"] == employee:
                checkpoints.setdefault(employee, {}).setdefault(leaf["seq"], []).append(bytes.fromhex(leaf["entryHash"]))
        cut = {chain["employee"]: chain for chain in manifest["cutoff"]["chains"]}
        for chain in manifest["ledger"]:
            employee = chain["employee"]
            found = self._walk(manifest["tenant"], chain, cut[employee], checkpoints.get(employee, {}))
            if found is not None:
                findings.append(found)
        return findings

    def _walk(self, tenant, chain, cut, leaves):
        """The first break of a chain: its file, then segment by segment its start, each line in its place and each checkpoint."""
        employee = chain["employee"]
        first = chain["segments"][0]["fromSeq"]
        data, problem, count = self.load(_ledger_path(employee))
        if data is None:
            return _chain_break(problem, employee, first, first)
        if (count if count is not None else _count_lines(data)) < 0:
            return _chain_break("MalformedLines", employee, first, first)
        lines = _ledger_lines(data)
        for segment in chain["segments"]:
            start = segment["fromSeq"]
            if segment["baseDate"] is not None:
                base = self.leaves.get(_proof_path(segment["baseDate"], employee))
                if base is None:
                    return _chain_break("MissingBase", employee, start, start)
                if base["employee"] != employee or base["seq"] != start - 1:
                    return _chain_break("BaseNotLeaf", employee, start, start)
                previous = bytes.fromhex(base["entryHash"])
            else:
                previous = genesis(tenant, employee)
            proven = start - 1
            seq = start
            while seq <= segment["toSeq"]:
                line = next(lines, None)
                if line is None:
                    return _chain_break("MissingEntries", employee, seq, seq)
                envelope = parse_entry(line)
                if envelope is None:
                    return _chain_break("MalformedEntry", employee, seq, seq)
                if envelope["tenant"] != tenant or envelope["employee"] != employee:
                    return _chain_break("WrongChain", employee, seq, seq)
                if envelope["seq"] != seq:
                    return _chain_break("SeqMismatch", employee, seq, seq)
                previous = entry_hash(previous, line)
                checkpoint = False
                if seq in leaves:
                    if any(hash_bytes != previous for hash_bytes in leaves[seq]):
                        return _chain_break("LeafMismatch", employee, seq, proven + 1)
                    checkpoint = True
                if seq == cut["seq"]:
                    if bytes.fromhex(cut["entryHash"]) != previous:
                        return _chain_break("CutoffMismatch", employee, seq, proven + 1)
                    checkpoint = True
                if checkpoint:
                    proven = seq
                seq += 1
        last = chain["segments"][-1]["toSeq"]
        return _chain_break("ExtraEntries", employee, last, last) if next(lines, None) is not None else None


def report_bytes(report):
    """The canonical bytes (JCS) of a report."""
    return _dumps(report)


VERIFY_EXIT_MISMATCH = 1


def report_exit_code(report):
    """0 Intact, 1 Mismatch, 3 Incomplete (ADR-IMP-012); 2, usage, is of the command line."""
    return {"Intact": 0, "Mismatch": VERIFY_EXIT_MISMATCH, "Incomplete": 3}[report["verdict"]]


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
    if (directory / "verify.json").exists():
        return _check_verify_vectors(directory)
    if (directory / "signature.json").exists():
        return _check_signature_vectors(directory)
    if not (directory / "chain.json").exists() and (directory / "proof.json").exists():
        return _check_package_vectors(directory)
    spec = json.loads((directory / "chain.json").read_text(encoding="utf-8"))["spec"]
    if spec == SPEC:
        return _check_ledger_vectors(directory)
    if spec == AUDIT_SPEC:
        return _check_audit_vectors(directory)
    if spec == ANCHOR_SPEC:
        return _check_anchor_vectors(directory)
    if spec == PLATFORM_SPEC:
        return _check_platform_anchor_vectors(directory)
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



def _platform_input(item):
    leaves = item.get("leaves")
    return item["platform"].encode("utf-8"), None if leaves is None else leaves.encode("utf-8")


def _platform_proof_of(platform_text, leaves, tenant_hash):
    """The proof of the tenant whose hash is tenant_hash, recomputed here from the document and the leaves of its day (the dict of _dumps)."""
    platform = json.loads(platform_text)
    ordered = _platform_ordered(leaves)
    hashes = platform_leaf_hashes(ordered)
    if merkle_root(hashes).hex() != platform["root"]:
        raise ValueError("the leaves are not those of the document")
    index = next(index for index, leaf in enumerate(ordered) if leaf[0] == tenant_hash)
    return {
        "v": 1, "date": platform["date"], "tenant": tenant_hash.hex(), "anchorSha256": ordered[index][1].hex(),
        "leafIndex": index, "leafCount": len(ordered), "auditPath": [node.hex() for node in audit_path(index, hashes)],
        "platformSha256": hashlib.sha256(platform_text.encode("utf-8")).hexdigest(),
    }


def _check_platform_anchor_vectors(directory):
    failures = []
    chain = json.loads((directory / "chain.json").read_text(encoding="utf-8"))
    if platform_genesis().hex() != chain["genesis"]:
        failures.append("platform: genesis")
    if hashlib.sha256(b"").hexdigest() != chain["emptyRoot"] or platform_root([]).hex() != chain["emptyRoot"]:
        failures.append("platform: empty root")
    for item in chain["tenants"]:
        if platform_tenant(item["tenant"]).hex() != item["hash"]:
            failures.append(f"platform: hash of {item['tenant']}")
    previous = platform_genesis()
    for day in chain["days"]:
        leaves = []
        anchors = {}
        for item in day["anchors"]:
            anchor_bytes = item["anchor"].encode("utf-8")
            anchor = parse_anchor(anchor_bytes)
            if not _canonical(anchor_bytes) or anchor["tenant"] != item["tenant"] or anchor["date"] != day["date"]:
                failures.append(f"platform {day['date']}: anchor of {item['tenant']}")
            leaves.append((platform_tenant(item["tenant"]), hashlib.sha256(anchor_bytes).digest()))
            anchors[item["tenant"]] = anchor_bytes
        ordered = _platform_ordered(leaves)
        expected_leaves = [
            {"tenant": tenant.hex(), "anchorSha256": anchor.hex(), "leaf": platform_leaf_data(tenant, anchor).decode("utf-8"),
             "leafHash": merkle_leaf(platform_leaf_data(tenant, anchor)).hex()}
            for tenant, anchor in ordered
        ]
        if expected_leaves != day["leaves"]:
            failures.append(f"platform {day['date']}: leaves")
        file = platform_leaves_file(leaves)
        if file.decode("utf-8") != day["leavesFile"] or hashlib.sha256(file).hexdigest() != day["leavesSha256"]:
            failures.append(f"platform {day['date']}: leaves file")
        if [leaf["tenant"] for leaf in parse_platform_leaves_file(file)] != [tenant.hex() for tenant, _ in ordered]:
            failures.append(f"platform {day['date']}: leaves file read back")
        root = platform_root(leaves)
        if root.hex() != day["root"]:
            failures.append(f"platform {day['date']}: root")
        document = {
            "v": 1, "date": day["date"], "basis": "UTC", "prevPlatformSha256": previous.hex(), "root": root.hex(),
            "generatedAt": day["generatedAt"], "generator": day["generator"],
        }
        if _dumps(document).decode("utf-8") != day["platform"]:
            failures.append(f"platform {day['date']}: document")
        previous = hashlib.sha256(_dumps(document)).digest()
        if previous.hex() != day["platformSha256"]:
            failures.append(f"platform {day['date']}: platformSha256")
        if sorted(item["tenant"] for item in day["proofs"]) != sorted(anchors):
            failures.append(f"platform {day['date']}: one proof per tenant with an anchor")
        for item in day["proofs"]:
            proof = _platform_proof_of(day["platform"], leaves, platform_tenant(item["tenant"]))
            if _dumps(proof).decode("utf-8") != item["proof"]:
                failures.append(f"platform {day['date']}: proof of {item['tenant']}")
            proof_bytes, platform_bytes = item["proof"].encode("utf-8"), day["platform"].encode("utf-8")
            if verify_platform_proof(proof_bytes, platform_bytes) is not None:
                failures.append(f"platform {day['date']}: proof of {item['tenant']} does not verify")
            if verify_platform_link(anchors[item["tenant"]], item["tenant"], proof_bytes, platform_bytes) is not None:
                failures.append(f"platform {day['date']}: link of {item['tenant']} does not verify")
    through = datetime.date.fromisoformat(chain["days"][-1]["date"])
    days = len(chain["days"])
    without = verify_platforms([(day["platform"].encode("utf-8"), None) for day in chain["days"]], through=through)
    with_leaves = verify_platforms([(day["platform"].encode("utf-8"), day["leavesFile"].encode("utf-8")) for day in chain["days"]], through=through)
    if without != (days, None, None) or with_leaves != (days, None, None):
        failures.append(f"platform chain: {without}, {with_leaves}")

    broken = json.loads((directory / "broken.json").read_text(encoding="utf-8"))
    for case in broken["cases"]:
        from_date = None if case.get("fromDate") is None else datetime.date.fromisoformat(case["fromDate"])
        start = None if case.get("previousPlatformSha256") is None else bytes.fromhex(case["previousPlatformSha256"])
        through = None if case.get("throughDate") is None else datetime.date.fromisoformat(case["throughDate"])
        count, broken_at, reason = verify_platforms([_platform_input(item) for item in case["platforms"]], from_date, start, through)
        got = {"count": count, "brokenAt": None if broken_at is None else broken_at.isoformat(), "break": reason}
        if got != case["expected"]:
            failures.append(f"platform broken {case['name']}: {got} != {case['expected']}")

    proofs = json.loads((directory / "proof.json").read_text(encoding="utf-8"))
    for case in proofs["cases"]:
        got = verify_platform_proof(case["proof"].encode("utf-8"), case["platform"].encode("utf-8"))
        if got != case["expected"]["break"]:
            failures.append(f"platform proof {case['name']}: {got} != {case['expected']['break']}")
    for case in proofs["links"]:
        got = verify_platform_link(case["anchor"].encode("utf-8"), case["tenant"], case["proof"].encode("utf-8"), case["platform"].encode("utf-8"))
        if got != case["expected"]["break"]:
            failures.append(f"platform link {case['name']}: {got} != {case['expected']['break']}")
    return failures


def _proof_of(anchor_text, employer, leaves, employee):
    """The proof of the leaf of employee under employer, recomputed here from the anchor and the leaves (the dict of _dumps)."""
    anchor = json.loads(anchor_text)
    employers = anchor["employers"]
    employer_index = next(index for index, element in enumerate(employers) if element["employer"] == employer)
    ordered = sorted(leaves, key=lambda leaf: leaf["employee"])
    hashes = [merkle_leaf(leaf_data(leaf["employee"], leaf["seq"], bytes.fromhex(leaf["entryHash"]))) for leaf in ordered]
    if merkle_root(hashes).hex() != employers[employer_index]["root"] or len(ordered) != employers[employer_index]["leafCount"]:
        raise ValueError("the leaves are not those of the employer")
    leaf_index = next(index for index, leaf in enumerate(ordered) if leaf["employee"] == employee)
    tenant_hashes = tenant_leaf_hashes(employers, anchor["audit"])
    return {
        "v": 1, "tenant": anchor["tenant"], "date": anchor["date"], "employer": employer,
        "leaf": {"employee": employee, "entryHash": ordered[leaf_index]["entryHash"], "seq": ordered[leaf_index]["seq"]},
        "leafIndex": leaf_index, "leafCount": len(ordered), "auditPath": [node.hex() for node in audit_path(leaf_index, hashes)],
        "employerIndex": employer_index, "tenantLeafCount": len(tenant_hashes), "tenantPath": [node.hex() for node in audit_path(employer_index, tenant_hashes)],
        "anchorSha256": hashlib.sha256(anchor_text.encode("utf-8")).hexdigest(),
    }


def _check_package_vectors(directory):
    failures = []
    anchor_days = json.loads((directory.parent / "anchor-v1" / "chain.json").read_text(encoding="utf-8"))["days"]
    anchored = {day["date"]: day["anchor"] for day in anchor_days}

    proofs = json.loads((directory / "proof.json").read_text(encoding="utf-8"))
    if proofs["spec"] != PROOF_SPEC:
        failures.append(f"proof: spec {proofs['spec']}")
    if proofs["anchors"] != anchored:
        failures.append("proof: the anchors are not those of anchor-v1")
    for vector in proofs["proofs"]:
        recomputed = _dumps(_proof_of(proofs["anchors"][vector["date"]], vector["employer"], vector["leaves"], vector["employee"])).decode("utf-8")
        if recomputed != vector["proof"]:
            failures.append(f"proof {vector['name']}: recomputed")
        if verify_proof(vector["proof"].encode("utf-8"), proofs["anchors"][vector["date"]].encode("utf-8")) is not None:
            failures.append(f"proof {vector['name']}: does not prove its leaf")
    for case in proofs["cases"]:
        got = verify_proof(case["proof"].encode("utf-8"), case["anchor"].encode("utf-8"))
        if got != case["expected"]["break"]:
            failures.append(f"proof case {case['name']}: {got} != {case['expected']['break']}")

    manifests = json.loads((directory / "manifest.json").read_text(encoding="utf-8"))
    if manifests["spec"] != MANIFEST_SPEC:
        failures.append(f"manifest: spec {manifests['spec']}")
    for vector in manifests["valid"]:
        if _dumps(vector["fields"]).decode("utf-8") != vector["manifest"]:
            failures.append(f"manifest {vector['name']}: canonical form")
        manifest, error = read_manifest(vector["manifest"].encode("utf-8"))
        if error is not None:
            failures.append(f"manifest {vector['name']}: {error}")
    for case in manifests["cases"]:
        _, error = read_manifest(case["manifest"].encode("utf-8"))
        if error != case["expected"]["error"]:
            failures.append(f"manifest case {case['name']}: {error} != {case['expected']['error']}")

    files = json.loads((directory / "files.json").read_text(encoding="utf-8"))
    manifest_text = files["manifest"].encode("utf-8")
    manifest, error = read_manifest(manifest_text)
    if error is not None:
        failures.append(f"files: the manifest is {error}")
        return failures
    package = [(path, _base64url(content)) for path, content in files["package"]]
    contents = dict(package)
    for day, text in anchored.items():
        if contents.get(f"anclajes/{day}.json") != text.encode("utf-8"):
            failures.append(f"files: anclajes/{day}.json is not the anchor of anchor-v1")
    for path, content in package:
        if path.startswith("pruebas/"):
            day = path.split("/")[1]
            if verify_proof(content, contents[f"anclajes/{day}.json"]) is not None:
                failures.append(f"files: {path} does not prove its leaf")
    for chain in manifest["ledger"]:
        lines = parse_ledger_lines(contents[f"ledger/{chain['employee']}.jsonl"])
        head = next(item for item in manifest["cutoff"]["chains"] if item["employee"] == chain["employee"])
        previous = genesis(json.loads(lines[0])["tenant"], chain["employee"])
        for line in lines:
            previous = entry_hash(previous, line)
        if len(lines) != head["seq"] or previous.hex() != head["entryHash"]:
            failures.append(f"files: the chain of {chain['employee']} does not end at its cutoff")
        rows = next(item["rows"] for item in manifest["files"] if item["path"] == f"ledger/{chain['employee']}.jsonl")
        if rows != len(lines):
            failures.append(f"files: rows of the chain of {chain['employee']}")
    for case in files["cases"]:
        replace = {path: _base64url(content) for path, content in case["replace"]}
        entries = [(path, replace.get(path, content)) for path, content in package if path not in case["remove"]]
        entries += [(path, _base64url(content)) for path, content in case["add"]]
        count, path, reason = verify_files(manifest, entries)
        got = {"count": count, "path": path, "break": reason}
        if got != case["expected"]:
            failures.append(f"files case {case['name']}: {got} != {case['expected']}")
    for case in files["ledgerFiles"]:
        lines = parse_ledger_lines(_base64url(case["file"]))
        got = None if lines is None else len(lines)
        if got != case["lines"]:
            failures.append(f"ledger file {case['name']}: {got} != {case['lines']}")
    return failures


def _p256_self_check():
    """The curve and the verifier against published values, before any vector: G is on the curve and of order n, and the signatures of RFC 6979
    A.2.5 verify with U (also with n - s), and not over the other message."""
    failures = []
    if not _p256_on_curve(P256_G) or _p256_multiply(P256_N, P256_G) is not None or _p256_multiply(P256_N - 1, P256_G) != (P256_G[0], P256_P - P256_G[1]):
        failures.append("P-256: G is not a point of order n")
    if not _p256_on_curve(RFC6979_U):
        failures.append("RFC 6979 A.2.5: U is not on the curve")
    for message, (r, s) in RFC6979_SIGNATURES.items():
        other = b"test" if message == b"sample" else b"sample"
        if not (ecdsa_p256_verify(RFC6979_U, message, r, s) and ecdsa_p256_verify(RFC6979_U, message, r, P256_N - s)) or ecdsa_p256_verify(RFC6979_U, other, r, s):
            failures.append(f"RFC 6979 A.2.5: the signature of {message.decode('ascii')}")
    return failures


def _check_signature_vectors(directory):
    failures = _p256_self_check()
    signatures = json.loads((directory / "signature.json").read_text(encoding="utf-8"))
    if signatures["spec"] != SIGNATURE_SPEC:
        failures.append(f"signature: spec {signatures['spec']}")
    manifests = signatures["manifests"]
    package = json.loads((directory.parent / "package-v1" / "manifest.json").read_text(encoding="utf-8"))
    for vector in package["valid"]:
        if manifests.get(vector["name"]) != vector["manifest"]:
            failures.append(f"signature: the manifest {vector['name']} is not the one of package-v1")
        if not any(case["manifest"] == vector["name"] and case["expected"]["break"] is None for case in signatures["cases"]):
            failures.append(f"signature: no valid signature of the manifest {vector['name']}")
    published = signatures["jwks"].encode("utf-8")
    jwks, error = read_jwks(published)
    if error is not None or canonicalize(published) != published or jwks["kids"] != ["export-signing-v1", "export-signing-v2"] or len(jwks["keys"]) != 2:
        failures.append("signature: the published JWK Set is not v1 and v2 in its canonical form")
    for case in signatures["cases"]:
        jwks, error = read_jwks(case["jwks"].encode("utf-8"))
        if error is not None:
            failures.append(f"signature case {case['name']}: the JWK Set is {error}")
            continue
        got = verify_signature(case["jws"].encode("utf-8"), manifests[case["manifest"]].encode("utf-8"), jwks)
        expected = (case["expected"]["break"], case["expected"]["kid"])
        if got != expected:
            failures.append(f"signature case {case['name']}: {got} != {expected}")

    keysets = json.loads((directory / "jwks.json").read_text(encoding="utf-8"))
    for case in keysets["cases"]:
        jwks, error = read_jwks(case["jwks"].encode("utf-8"))
        got = {
            "error": error,
            "keys": None if jwks is None else sorted(jwks["keys"], key=_utf16_order),
            "kids": None if jwks is None else jwks["kids"],
        }
        if got != case["expected"]:
            failures.append(f"jwks case {case['name']}: {got} != {case['expected']}")
    return failures


def _verify_case_source(entries, unreadable):
    def opener(index):
        if entries[index][0] in unreadable:
            raise OSError(f"{entries[index][0]} cannot be read")
        return io.BytesIO(entries[index][1])

    return PackageSource([path for path, _ in entries], opener)


def _verify_case_entries(vectors, case):
    removed = set(case["remove"])
    replaced = {path: _base64url(content) for path, content in case["replace"]}
    entries = [(path, replaced.get(path, _base64url(content))) for path, content in vectors["package"] if path not in removed]
    return entries + [(path, _base64url(content)) for path, content in case["add"]]


def _check_verify_vectors(directory):
    failures = []
    vectors = json.loads((directory / "verify.json").read_text(encoding="utf-8"))
    if vectors["spec"] != VERIFY_SPEC:
        failures.append(f"verify: spec {vectors['spec']}")
    signatures = json.loads((directory.parent / "signature-v1" / "signature.json").read_text(encoding="utf-8"))
    if vectors["jwks"]["published"] != signatures["jwks"]:
        failures.append("verify: the published JWK Set is not the one of signature-v1")
    # The package is coherent: the intact case passes steps 1 to 5 here, on its own, and only step 6 (31c-2) is not evaluated.
    intact = vectors["cases"][0]
    published, _ = read_jwks(vectors["jwks"]["published"].encode("utf-8"))
    report = verify_package(_verify_case_source(_verify_case_entries(vectors, intact), set()), published, vectors["tool"])
    if [step["status"] for step in report["steps"]] != ["passed"] * 5 + ["notEvaluated"] or report["anchorStart"] is None:
        failures.append(f"verify: the intact package does not pass steps 1 to 5: {report_bytes(report).decode('utf-8')}")

    seen = set()
    for case in vectors["cases"]:
        name = case["name"]
        jwks = None
        if case["jwks"] is not None:
            jwks, error = read_jwks(vectors["jwks"][case["jwks"]].encode("utf-8"))
            if error is not None:
                failures.append(f"verify case {name}: the JWK Set is {error}")
                continue
        limit = MAX_ENTRY_BYTES if case["maxEntryBytes"] is None else case["maxEntryBytes"]
        entries = _verify_case_entries(vectors, case)
        report = verify_package(_verify_case_source(entries, set(case["unreadable"])), jwks, vectors["tool"], limit)
        expected = case["expected"]["report"]
        if report_bytes(report).decode("utf-8") != expected:
            failures.append(f"verify case {name}: the report is {report_bytes(report).decode('utf-8')}")
        if report_exit_code(report) != case["expected"]["exitCode"]:
            failures.append(f"verify case {name}: exit code {report_exit_code(report)} != {case['expected']['exitCode']}")
        if canonicalize(expected.encode("utf-8")) != expected.encode("utf-8"):
            failures.append(f"verify case {name}: the report is not canonical")
        for step in report["steps"]:
            seen.update(finding["code"] for finding in step["findings"])
            seen.add(step["reason"])

        # The same entries in a ZIP (written with zipfile, read with zip_source) give the same report; an entry that cannot be read is of the source
        # in memory.
        if not case["unreadable"]:
            buffer = io.BytesIO()
            with warnings.catch_warnings():
                warnings.simplefilter("ignore")  # A repeated name is a case, not a mistake.
                with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
                    for path, content in entries:
                        archive.writestr(path, content)
            zipped = verify_package(zip_source(buffer), jwks, vectors["tool"], limit)
            if report_bytes(zipped).decode("utf-8") != expected:
                failures.append(f"verify case {name}: the report of the ZIP is {report_bytes(zipped).decode('utf-8')}")
    missing = (set(FINDING_CODES) | set(VERIFY_REASONS)) - seen
    if missing:
        failures.append(f"verify: no case gives {sorted(missing)}")

    # A folder with the intact package gives the report of the first case; a path with a lone surrogate is written with U+FFFD.
    with tempfile.TemporaryDirectory() as folder:
        for path, content in _verify_case_entries(vectors, intact):
            target = Path(folder, *path.split("/"))
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
        if report_bytes(verify_package(folder, published, vectors["tool"])).decode("utf-8") != intact["expected"]["report"]:
            failures.append("verify: the report of the package in a folder is another")
    entries = _verify_case_entries(vectors, intact) + [("datos/\ud800x.csv", b"1"), ("\udc00", b"2")]
    findings = verify_package(_verify_case_source(entries, set()), published, vectors["tool"])["steps"][0]["findings"]
    if findings != [{"code": "ExtraFile", "path": "datos/�x.csv"}, {"code": "ExtraFile", "path": "�"}]:
        failures.append(f"verify: the paths with a lone surrogate are written as {findings}")
    failures += _check_late_failure(vectors, intact, published)
    failures += _check_verify_command(vectors, intact)
    failures += _check_usage()
    failures += _check_zip_source()
    # packages.json (what the writer writes today) and every frozen set of golden packages beside it (packages-before-16b.json, BLK-F1-016 16b).
    for name in sorted(path.name for path in directory.glob("packages*.json")):
        failures += _check_package_cases(directory, vectors, name)
    return failures


def _check_package_cases(directory, verify_vectors, name="packages.json"):
    """31b-2: the cases of packages.json over the golden packages that the real writer wrote (packages/*.zip, each with its SHA-256). The entries of a
    package are those zip_source reads from its ZIP, in their order; a case removes, adds or replaces entries as in verify.json, then flips the lowest
    bit of a byte ('flip': path and offset). Each report is the one the case expects, byte for byte; a case that changes nothing is also the report of
    the ZIP itself."""
    failures = []
    vectors = json.loads((directory / name).read_text(encoding="utf-8"))
    if vectors["spec"] != VERIFY_SPEC:
        failures.append(f"packages: spec {vectors['spec']}")
    if vectors["jwks"]["published"] != verify_vectors["jwks"]["published"]:
        failures.append("packages: the published JWK Set is not the one of verify.json")
    packages = {}
    for package in vectors["packages"]:
        data = (directory / package["path"]).read_bytes()
        if hashlib.sha256(data).hexdigest() != package["sha256"]:
            failures.append(f"packages: {package['path']} is not the ZIP packages.json names (regenerate packages.json after the ZIPs)")
            continue
        source = zip_source(io.BytesIO(data))
        entries = []
        for index, path in enumerate(source.paths):
            with source.open(index) as stream:
                content = bytearray()
                while chunk := stream.read(1 << 16):
                    content += chunk
                entries.append((path, bytes(content)))
        packages[package["name"]] = (data, entries)
    for case in vectors["cases"]:
        name = case["name"]
        if case["package"] not in packages:
            failures.append(f"package case {name}: no package {case['package']}")
            continue
        data, entries = packages[case["package"]]
        removed = set(case["remove"])
        replaced = {path: _base64url(content) for path, content in case["replace"]}
        changed = [(path, replaced.get(path, content)) for path, content in entries if path not in removed]
        changed += [(path, _base64url(content)) for path, content in case["add"]]
        for path, offset in case["flip"]:
            changed = [(entry, bytes(content[:offset]) + bytes([content[offset] ^ 0x01]) + bytes(content[offset + 1:])) if entry == path else (entry, content)
                       for entry, content in changed]
        jwks = None
        if case["jwks"] is not None:
            jwks, error = read_jwks(vectors["jwks"][case["jwks"]].encode("utf-8"))
            if error is not None:
                failures.append(f"package case {name}: the JWK Set is {error}")
                continue
        expected = case["expected"]["report"]
        report = verify_package(_verify_case_source(changed, set()), jwks, vectors["tool"])
        if report_bytes(report).decode("utf-8") != expected:
            failures.append(f"package case {name}: the report is {report_bytes(report).decode('utf-8')}")
        if report_exit_code(report) != case["expected"]["exitCode"]:
            failures.append(f"package case {name}: exit code {report_exit_code(report)} != {case['expected']['exitCode']}")
        if not (case["remove"] or case["add"] or case["replace"] or case["flip"]):
            zipped = verify_package(zip_source(io.BytesIO(data)), jwks, vectors["tool"])
            if report_bytes(zipped).decode("utf-8") != expected:
                failures.append(f"package case {name}: the report of the ZIP is {report_bytes(zipped).decode('utf-8')}")
    if len(vectors["cases"]) < 20 or {case["package"] for case in vectors["cases"]} != set(packages):
        failures.append("packages: fewer than 20 cases, or a golden package without a case")
    return failures


class _FailingStream(io.BytesIO):
    """The bytes of an entry up to fail_at, then ZipFormatError in the read that would give the next one (or the end): a ZIP entry damaged there."""

    def __init__(self, data, fail_at):
        super().__init__(data[:fail_at])

    def read(self, size=-1):
        data = super().read(size)
        if not data and size != 0:
            raise ZipFormatError("the entry is damaged here")
        return data


def _check_late_failure(vectors, intact, published):
    """31b-1, from the review of #360 (TST_045_a_stream_that_fails_after_the_listed_size... in C#): a stream that fails after the listed size plus one
    byte is SizeMismatch in step 1, in ledger/ as in datos/, and UnreadableEntry for step 3, which reads it whole; inside that window, UnreadableEntry for
    both."""
    failures = []
    entries = _verify_case_entries(vectors, intact)
    paths = [path for path, _ in entries]
    ledger = sorted((path for path in paths if path.startswith("ledger/")), key=_utf16_order)[0]

    def source(path, data, fail_at):
        return PackageSource(paths, lambda index: _FailingStream(data, fail_at) if paths[index] == path else io.BytesIO(entries[index][1]))

    def longer(path):
        data = entries[paths.index(path)][1]
        return data + data[: data.index(b"\n") + 1]

    def findings(report, step):
        return [(finding["code"], finding["path"], finding.get("seq"), finding.get("fromSeq")) for finding in report["steps"][step - 1]["findings"]]

    data = longer(ledger)
    report = verify_package(source(ledger, data, len(data)), published, vectors["tool"])
    if findings(report, 1) != [("SizeMismatch", ledger, None, None)] or findings(report, 3) != [("UnreadableEntry", ledger, 1, 1)]:
        failures.append(f"verify: a ledger file that fails after its listed size gives {findings(report, 1)} and {findings(report, 3)}")
    listed = entries[paths.index(ledger)][1]
    report = verify_package(source(ledger, listed, len(listed) // 2), published, vectors["tool"])
    if findings(report, 1) != [("UnreadableEntry", ledger, None, None)] or [code for code, *_ in findings(report, 3)] != ["UnreadableEntry"]:
        failures.append(f"verify: a ledger file that fails inside its listed size gives {findings(report, 1)} and {findings(report, 3)}")
    data = longer("datos/marcajes.csv")
    report = verify_package(source("datos/marcajes.csv", data, len(data)), published, vectors["tool"])
    if findings(report, 1) != [("SizeMismatch", "datos/marcajes.csv", None, None)]:
        failures.append(f"verify: datos/marcajes.csv that fails after its listed size gives {findings(report, 1)}")
    return failures


def _zip_build(entries, comment=b"", zip64=False, suffix=b"", entries_on_disk=None):
    """A ZIP written byte by byte, for the checks of zip_source (the ZipBuilder of the C# tests writes the same bytes). Each entry is a dict: name
    (bytes), data, and to break a rule: method (8 by default), flags, crc, csize, usize, compressed (the raw data), local_name, local_flags,
    local_method, extra (of the central directory) and disk. zip64 writes every size and offset in Zip64 fields and records."""
    out, records = bytearray(), bytearray()
    for entry in entries:
        data, method, flags = entry.get("data", b""), entry.get("method", _ZIP_DEFLATED), entry.get("flags", 0)
        if "compressed" in entry:
            compressed = entry["compressed"]
        elif method == _ZIP_DEFLATED:
            deflater = zlib.compressobj(9, zlib.DEFLATED, -15)
            compressed = deflater.compress(data) + deflater.flush()
        else:
            compressed = data
        crc, csize, usize = entry.get("crc", zlib.crc32(data)), entry.get("csize", len(compressed)), entry.get("usize", len(data))
        offset, local_name, extra = len(out), entry.get("local_name", entry["name"]), entry.get("extra", b"")
        sizes = (_ZIP_MARKER32, _ZIP_MARKER32, _ZIP_MARKER32) if zip64 else (csize, usize, offset)
        if zip64:
            extra = struct.pack("<HHQQQ", _ZIP_ZIP64_FIELD, 24, usize, csize, offset) + extra
        out += struct.pack(
            "<IHHHHHIIIHH", _ZIP_LOCAL, 20, entry.get("local_flags", flags), entry.get("local_method", method), 0, 0x21, crc, sizes[0], sizes[1],
            len(local_name), 0,
        ) + local_name + compressed
        records += struct.pack(
            "<IHHHHHHIIIHHHHHII", _ZIP_CENTRAL, 45 if zip64 else 20, 45 if zip64 else 20, flags, method, 0, 0x21, crc, sizes[0], sizes[1],
            len(entry["name"]), len(extra), 0, entry.get("disk", 0), 0, 0, sizes[2],
        ) + entry["name"] + extra
    directory_offset, count = len(out), len(entries) if entries_on_disk is None else entries_on_disk
    out += records
    if zip64:
        record_offset = len(out)
        out += struct.pack("<IQHHIIQQQQ", _ZIP64_END, 44, 45, 45, 0, 0, count, count, len(records), directory_offset)
        out += struct.pack("<IIQI", _ZIP64_LOCATOR, 0, record_offset, 1)
        out += struct.pack("<IHHHHIIH", _ZIP_END, 0, 0, _ZIP_MARKER16, _ZIP_MARKER16, _ZIP_MARKER32, _ZIP_MARKER32, len(comment))
    else:
        out += struct.pack("<IHHHHIIH", _ZIP_END, 0, 0, count, count, len(records), directory_offset, len(comment))
    return bytes(out + comment + suffix)


class _CountingFile(io.BytesIO):
    """A file in memory that counts the bytes read from it: the check that a decompression bomb is inflated only as far as it is read."""

    def __init__(self, data):
        super().__init__(data)
        self.read_bytes = 0

    def read(self, size=-1):
        data = super().read(size)
        self.read_bytes += len(data)
        return data


def _zip_rule_cases():
    """(name, bytes of the ZIP, expected): expected is None for a file that is not a ZIP that can be read, else the list of (path, bytes or None for an
    entry that cannot be read). The same cases, with the same names, are ZipRuleTests of tests/Jornada.Verifier.Cli.Tests."""
    text = b"contenido de prueba\n" * 20
    entry = {"name": b"a.txt", "data": text}
    deflater = zlib.compressobj(9, zlib.DEFLATED, -15)
    deflated = deflater.compress(text) + deflater.flush()
    damaged = bytes([0xFF]) + deflated[1:]
    end = struct.pack("<IHHHHIIH", _ZIP_END, 0, 0, 0, 0, 0, 0, 0)
    one = _zip_build([entry])
    cases = [
        ("stored and deflated", _zip_build([dict(entry, method=_ZIP_STORED), {"name": b"b/c.txt", "data": text}]),
         [("a.txt", text), ("b/c.txt", text)]),
        ("empty archive", end, []),
        ("empty entry", _zip_build([{"name": b"vacio", "data": b""}, {"name": b"vacio2", "data": b"", "method": _ZIP_STORED}]),
         [("vacio", b""), ("vacio2", b"")]),
        ("name without the UTF-8 flag is code page 437", _zip_build([dict(entry, name=b"\x80\xa4\xe1.txt")]), [("\u00c7\u00f1\u00df.txt", text)]),
        ("name with the UTF-8 flag", _zip_build([dict(entry, name="ñ.txt".encode("utf-8"), flags=_ZIP_UTF8)]), [("ñ.txt", text)]),
        ("name with the UTF-8 flag that is not UTF-8", _zip_build([dict(entry, name=b"\xa4.txt", flags=_ZIP_UTF8)]), None),
        ("name with the UTF-8 flag that encodes a surrogate", _zip_build([dict(entry, name=b"\xed\xa0\x80.txt", flags=_ZIP_UTF8)]), None),
        ("name with the UTF-8 flag in an overlong form", _zip_build([dict(entry, name=b"\xc0\xaf.txt", flags=_ZIP_UTF8)]), None),
        ("entries of directories are left out", _zip_build([{"name": b"d/", "data": b""}, dict(entry, name=b"d/a.txt")]), [("d/a.txt", text)]),
        ("a repeated entry is listed twice", _zip_build([entry, entry]), [("a.txt", text), ("a.txt", text)]),
        ("names with .., a backslash, NUL and an absolute path are names",
         _zip_build([dict(entry, name=b"../a.txt"), dict(entry, name=b"b\\c.txt"), dict(entry, name=b"d\x00e"), dict(entry, name=b"/f")]),
         [("../a.txt", text), ("b\\c.txt", text), ("d\x00e", text), ("/f", text)]),
        ("comment of the archive", _zip_build([entry], comment=b"comentario"), [("a.txt", text)]),
        ("Zip64 records and fields", _zip_build([entry, dict(entry, name=b"b.txt", method=_ZIP_STORED)], zip64=True),
         [("a.txt", text), ("b.txt", text)]),
        ("CRC-32 that does not match", _zip_build([dict(entry, crc=zlib.crc32(text) ^ 1)]), [("a.txt", None)]),
        ("CRC-32 that does not match, stored", _zip_build([dict(entry, method=_ZIP_STORED, crc=zlib.crc32(text) ^ 1)]), [("a.txt", None)]),
        ("encrypted", _zip_build([dict(entry, flags=1)]), [("a.txt", None)]),
        ("encrypted in the local header only", _zip_build([dict(entry, local_flags=1)]), [("a.txt", None)]),
        ("patched data (bit 5)", _zip_build([dict(entry, flags=1 << 5)]), [("a.txt", None)]),
        ("strong encryption (bit 6)", _zip_build([dict(entry, flags=1 << 6)]), [("a.txt", None)]),
        ("Deflate64", _zip_build([dict(entry, method=9, compressed=deflated)]), [("a.txt", None)]),
        ("BZIP2", _zip_build([dict(entry, method=12, compressed=deflated)]), [("a.txt", None)]),
        ("method of the local header", _zip_build([dict(entry, local_method=_ZIP_STORED)]), [("a.txt", None)]),
        ("stored with another compressed size", _zip_build([dict(entry, method=_ZIP_STORED, csize=len(text) - 1)]), [("a.txt", None)]),
        ("name of the local header", _zip_build([dict(entry, local_name=b"b.txt")]), [("a.txt", None)]),
        ("Info-ZIP Unicode Path field", _zip_build([dict(entry, extra=struct.pack("<HHB", _ZIP_UNICODE_PATH_FIELD, 1, 1))]), [("a.txt", None)]),
        ("other extra fields", _zip_build([dict(entry, extra=struct.pack("<HH", 0x5455, 5) + b"\x01\x00\x00\x00\x00")]), [("a.txt", text)]),
        ("data longer than its size", _zip_build([dict(entry, usize=len(text) - 1)]), [("a.txt", None)]),
        ("data shorter than its size", _zip_build([dict(entry, usize=len(text) + 1)]), [("a.txt", None)]),
        ("Deflate cut", _zip_build([dict(entry, compressed=deflated[: len(deflated) // 2])]), [("a.txt", None)]),
        ("Deflate damaged", _zip_build([dict(entry, compressed=damaged)]), [("a.txt", None)]),
        ("Deflate with bytes after its end", _zip_build([dict(entry, compressed=deflated + b"resto")]), [("a.txt", text)]),
        ("not a ZIP", b"PK\x03\x04 no es un ZIP", None),
        ("empty file", b"", None),
        ("bytes after the end record", one + b"x", None),
        ("bytes before the archive", b"x" + one, None),
        ("an entry more than the central directory holds", _zip_build([entry], entries_on_disk=2), None),
        ("an entry less than the central directory holds", _zip_build([entry, entry], entries_on_disk=1), None),
        ("an entry on another disk", _zip_build([dict(entry, disk=1)]), None),
        ("an extra field cut", _zip_build([dict(entry, extra=struct.pack("<HH", 0x5455, 9) + b"\x01")]), None),
        ("two Zip64 fields", _zip_build([dict(entry, extra=struct.pack("<HHQQQ", 1, 24, len(text), len(deflated), 0))], zip64=True), None),
        ("Zip64 markers without a Zip64 record", one[:-22] + struct.pack("<IHHHHIIH", _ZIP_END, 0, 0, 1, 1, _ZIP_MARKER32, *struct.unpack_from(
            "<IH", one, len(one) - 6)), None),
    ]
    return cases


def _check_zip_source():
    """The rules of zip_source (ADR-IMP-012 point 14) on ZIPs written byte by byte, and a decompression bomb that is read only as far as asked."""
    failures = []
    for name, data, expected in _zip_rule_cases():
        try:
            source = zip_source(io.BytesIO(data))
        except ZipFormatError:
            if expected is not None:
                failures.append(f"zip {name}: it is not read as a ZIP")
            continue
        if expected is None:
            failures.append(f"zip {name}: it is read as a ZIP")
            continue
        found = []
        for index, path in enumerate(source.paths):
            try:
                with source.open(index) as stream:
                    content = bytearray()
                    while chunk := stream.read(65536):
                        content += chunk
                found.append((path, bytes(content)))
            except UNREADABLE:
                found.append((path, None))
        if found != expected:
            failures.append(f"zip {name}: {found!r}")

    # 64 MiB of zeros declared as such: reading 11 bytes reads a few KiB of the archive and inflates no more than it asked for.
    deflater = zlib.compressobj(9, zlib.DEFLATED, -15)
    bomb = deflater.compress(bytes(64 * 1024 * 1024)) + deflater.flush()
    archive = _CountingFile(_zip_build([{"name": b"bomba", "data": b"", "compressed": bomb, "usize": 64 * 1024 * 1024, "crc": 0}]))
    source = zip_source(archive)
    archive.read_bytes = 0
    with source.open(0) as stream:
        if stream.read(11) != bytes(11) or archive.read_bytes > 16 * 1024 or len(bomb) < 32 * 1024:
            failures.append(f"zip bomb: {archive.read_bytes} bytes of {len(bomb)} read for 11 bytes")
    return failures


def _check_verify_command(vectors, intact):
    """The exit codes of the command verify (ADR-IMP-012): the report of a package (a ZIP or a folder; --json changes nothing here), 2 for usage, a
    JWK Set or a package path that cannot be read, 1 without a report for a file that is not a ZIP; an entry that cannot be read inside a package
    stays a finding of the report."""
    failures = []
    written = report_bytes(dict(json.loads(intact["expected"]["report"]), tool=VERIFY_TOOL)) + b"\n"
    with tempfile.TemporaryDirectory() as folder:
        jwks = Path(folder, "jwks.json")
        jwks.write_text(vectors["jwks"]["published"], encoding="utf-8")
        package = Path(folder, "paquete.zip")
        with zipfile.ZipFile(package, "w", zipfile.ZIP_DEFLATED) as archive:
            for path, content in _verify_case_entries(vectors, intact):
                archive.writestr(path, content)
        unfolded = Path(folder, "paquete")
        for path, content in _verify_case_entries(vectors, intact):
            target = unfolded.joinpath(*path.split("/"))
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
        # The manifest of the package with a CRC-32 that does not match: a finding of the report, exit code 1.
        crc = Path(folder, "crc.zip")
        entries = [{"name": path.encode("utf-8"), "data": content} for path, content in _verify_case_entries(vectors, intact)]
        crc.write_bytes(_zip_build([dict(entry, crc=zlib.crc32(entry["data"]) ^ 1) if entry["name"] == b"manifest.json" else entry for entry in entries]))
        damaged = Path(folder, "danado.zip")
        damaged.write_bytes(b"PK\x03\x04 no es un ZIP")
        missing = str(Path(folder, "no-existe"))
        # A pipe is never opened (opening it for reading would wait for a writer): usage, as for jornada-verify (review of #361). A device one can seek
        # in (/dev/null) is read as a file: empty, it is not a ZIP, so 1 without a report (review of #362). Both only where the platform has them.
        pipes = []
        if hasattr(os, "mkfifo"):
            pipe = Path(folder, "tuberia.zip")
            os.mkfifo(pipe)
            pipes.append(([str(pipe), "--json"], 2, b""))
        if os.path.exists("/dev/null"):
            pipes.append((["/dev/null", "--json"], VERIFY_EXIT_MISMATCH, b""))
        for arguments, expected, report in pipes + [
            ([str(package), "--jwks", str(jwks)], 3, written),
            (["--json", "--jwks", str(jwks), str(package)], 3, written),
            ([str(unfolded), "--jwks", str(jwks), "--json"], 3, written),
            (["--jwks", str(jwks), "--", str(package)], 3, written),
            ([str(crc), "--jwks", str(jwks)], VERIFY_EXIT_MISMATCH, None),
            ([str(package), "--jwks", missing], 2, b""),
            ([missing, "--jwks", str(jwks)], 2, b""),
            ([missing], 2, b""),
            ([str(damaged)], VERIFY_EXIT_MISMATCH, b""),
            ([str(package), "--jwks"], 2, b""),
            ([str(package), "--json", "--json"], 2, b""),
            ([str(package), str(package)], 2, b""),
            ([str(package), "--otra"], 2, b""),
            ([], 2, b""),
        ]:
            out, err = io.TextIOWrapper(io.BytesIO(), encoding="utf-8"), io.StringIO()
            saved = sys.stdout, sys.stderr
            sys.stdout, sys.stderr = out, err
            try:
                code = _verify_command(arguments)
            finally:
                sys.stdout, sys.stderr = saved
            out.flush()
            stdout = out.buffer.getvalue()
            if code != expected:
                failures.append(f"verify command {arguments}: exit code {code} != {expected}")
            if report is not None and stdout != report:
                failures.append(f"verify command {arguments}: it writes {stdout[:200]!r}")
            if report is None and b'"UnreadableEntry"' not in stdout:
                failures.append(f"verify command {arguments}: the entry that cannot be read is not in the report")
            if report == b"" and not err.getvalue():
                failures.append(f"verify command {arguments}: no message on stderr")
        # What opens and does not let one seek (a pipe that is not a FIFO to os.stat, such as /dev/stdin from a pipe on some systems): usage, closed and
        # without a report; the stream is replaced so that the case runs the same on every platform (review of #362).
        unseekable = []

        def opener(path, mode):
            unseekable.append(_Unseekable())
            return unseekable[-1]

        out, err = io.TextIOWrapper(io.BytesIO(), encoding="utf-8"), io.StringIO()
        saved = sys.stdout, sys.stderr
        sys.stdout, sys.stderr = out, err
        try:
            code = _verify_command([str(package), "--json"], opener=opener)
        finally:
            sys.stdout, sys.stderr = saved
        out.flush()
        if code != 2 or out.buffer.getvalue() or not err.getvalue() or len(unseekable) != 1 or not unseekable[0].closed:
            failures.append(f"verify command on a stream one cannot seek in: exit code {code}, closed {[stream.closed for stream in unseekable]}")
    return failures


def _check_usage():
    """The help and the usage of the command line (part 31i): -h, --help and --ayuda alone, and alone after verify, write the usage in es-MX on
    standard output and give 0 with nothing on standard error; every other command line that is not a command gives 2, with why and the usage on
    standard error and nothing on standard output."""
    failures = []
    cases = [([option], 0, USAGE) for option in HELP_OPTIONS] + [(["verify", option], 0, VERIFY_USAGE) for option in HELP_OPTIONS]
    cases += [
        ([], 2, None),
        (["--ayuda", "verify"], 2, None),
        (["-h", "check-vectors", "vectors/v1"], 2, None),
        (["check-vectors", "vectors/v1", "--help"], 2, None),
        (["check-vectors"], 2, None),
        (["comprobar", "vectors/v1"], 2, None),
        (["verify"], 2, None),
        (["verify", "paquete.zip", "--ayuda"], 2, None),
        (["verify", "--help", "paquete.zip"], 2, None),
        (["verify", "-h", "-h"], 2, None),
    ]
    for arguments, expected, usage in cases:
        out, err = io.StringIO(), io.StringIO()
        saved = sys.stdout, sys.stderr
        sys.stdout, sys.stderr = out, err
        try:
            code = main(arguments)
        finally:
            sys.stdout, sys.stderr = saved
        if code != expected:
            failures.append(f"command line {arguments}: exit code {code} != {expected}")
        if usage is not None and (out.getvalue() != usage or not usage.startswith("Uso: ") or err.getvalue()):
            failures.append(f"command line {arguments}: the help is not the usage on standard output alone")
        if usage is None and (out.getvalue() or "uso: " not in err.getvalue()):
            failures.append(f"command line {arguments}: the usage is not on standard error alone")
    return failures


class _Unseekable(io.RawIOBase):
    """A stream that opens and reads nothing, in which one cannot seek: what a pipe gives once a writer opens it."""

    def readable(self):
        return True

    def seekable(self):
        return False

    def readinto(self, buffer):
        return 0


HELP_OPTIONS = ("-h", "--help", "--ayuda")

VERIFY_USAGE = """Uso: python3 -I jornada_ledger_ref.py verify <paquete.zip|carpeta> [--jwks archivo] [--json]
     python3 -I jornada_ledger_ref.py verify --ayuda

Verifica sin red un paquete probatorio de Checador Digital, un ZIP o la carpeta extraída: los archivos contra
manifest.json, la firma manifest.jws, las cadenas de registros, las pruebas de inclusión y la cadena de anclajes
(pasos 1 a 5 de jornada-verify). Escribe el reporte jornada-verify-report/v1 en JSON canónico: los mismos bytes
que jornada-verify --json, salvo el valor de "tool".

  --jwks archivo     verifica la firma con este JWK Set; sin él, la firma queda sin verificar (NoKeys).
  --json             se acepta como en jornada-verify; este comando siempre escribe el reporte en JSON.
  --                 termina las opciones: lo que sigue es el paquete, aunque empiece con "-".
  -h, --help, --ayuda
                     muestra esta ayuda; va sola.

Código de salida: 0 íntegro, 1 no coincide (también un archivo que no es un ZIP, sin reporte),
2 uso o una ruta que no se puede leer, 3 incompleto.
"""

USAGE = """Uso: python3 -I jornada_ledger_ref.py verify <paquete.zip|carpeta> [--jwks archivo] [--json]
     python3 -I jornada_ledger_ref.py check-vectors <carpeta de vectores>
     python3 -I jornada_ledger_ref.py --ayuda

Verificador de referencia de Checador Digital: un solo archivo, Python 3.10 o posterior, solo la biblioteca
estándar. Es independiente de jornada-verify y da el mismo reporte, salvo el valor de "tool".

  verify             verifica sin red un paquete probatorio, un ZIP o la carpeta extraída (pasos 1 a 5),
                     y escribe el reporte jornada-verify-report/v1 en JSON. Ayuda: verify --ayuda.
  check-vectors      recalcula los vectores dorados de una carpeta: vectors/v1, audit-v1, anchor-v1,
                     package-v1, signature-v1, verify-v1 o platform-anchor-v1.
  -h, --help, --ayuda
                     muestra esta ayuda; va sola.

Código de salida de verify: 0 íntegro, 1 no coincide, 2 uso o una ruta que no se puede leer, 3 incompleto.
Código de salida de check-vectors: 0 los vectores coinciden, 1 alguno no coincide, 2 uso.
"""


def _verify_usage(message=None):
    if message is not None:
        print(message, file=sys.stderr)
    print(
        "uso: jornada_ledger_ref.py verify <paquete.zip|carpeta> [--jwks archivo] [--json]\n"
        "ayuda: jornada_ledger_ref.py verify --ayuda",
        file=sys.stderr,
    )
    return 2


def _verify_command(arguments, opener=open):
    """verify <package.zip | folder> [--jwks <file>] [--json]: prints the canonical report and gives its exit code. The options go in any order, each
    once, and "--" ends them; --json is the option of jornada-verify that asks for the report, and this command writes only the report. 2 is usage
    (ADR-IMP-012): arguments out of their form, a JWK Set that cannot be read or is not valid, a package path that does not exist, a path that is not a
    file one can seek in (a pipe, which is never opened: opening it for reading waits for a writer; SUPUESTO 51 of the plan) or a folder that cannot be
    listed. A file that is not a ZIP that can be read (zip_source) is 1, without a report; an entry that cannot be read inside a package is a finding of
    the report, not an error of the command. opener opens the package file; check-vectors replaces it to give a stream one cannot seek in on any
    platform. -h, --help or --ayuda alone prints VERIFY_USAGE with exit code 0; with a package or another option it is usage, 2, as --ayuda of
    jornada-verify."""
    if len(arguments) == 1 and arguments[0] in HELP_OPTIONS:
        sys.stdout.write(VERIFY_USAGE)
        return 0
    package, jwks_path, options, rest = None, None, set(), list(arguments)
    while rest:
        argument = rest.pop(0)
        if argument in HELP_OPTIONS:
            return _verify_usage(f"{argument} va sola, sin paquete ni otras opciones")
        if argument == "--" and "--" not in options:
            options.add(argument)
            if len(rest) != 1 or package is not None:
                return _verify_usage()
            package = rest.pop(0)
        elif argument in ("--jwks", "--json") and argument not in options:
            options.add(argument)
            if argument == "--jwks":
                if not rest:
                    return _verify_usage("falta el archivo de --jwks")
                jwks_path = rest.pop(0)
        elif package is None and not argument.startswith("-"):
            package = argument
        else:
            return _verify_usage(f"argumento no reconocido: {argument}")
    if package is None:
        return _verify_usage("falta el paquete")
    jwks = None
    if jwks_path is not None:
        try:
            data = Path(jwks_path).read_bytes()
        except OSError as error:
            print(f"no se pudo leer el JWK Set: {error.strerror or error}", file=sys.stderr)
            return 2
        jwks, error = read_jwks(data)
        if error is not None:
            print(f"el JWK Set no es válido: {error}", file=sys.stderr)
            return 2
    if os.path.isdir(package):
        try:
            source = directory_source(package)
        except OSError as error:
            print(f"no se pudo leer la carpeta del paquete: {error.strerror or error}", file=sys.stderr)
            return 2
        report = verify_package(source, jwks)
    else:
        try:
            mode = os.stat(package).st_mode
            handle = None if stat.S_ISFIFO(mode) or stat.S_ISSOCK(mode) else opener(package, "rb")
        except OSError as error:
            print(f"no se pudo abrir el paquete: {error.strerror or error}", file=sys.stderr)
            return 2
        if handle is None or not handle.seekable():
            if handle is not None:
                handle.close()
            print("el paquete debe ser un archivo, no una tubería", file=sys.stderr)
            return 2
        with handle:
            try:
                source = zip_source(handle)
            except (ZipFormatError, EOFError, OSError) as error:
                print(f"el paquete no es un ZIP que se pueda leer: {error}", file=sys.stderr)
                return VERIFY_EXIT_MISMATCH
            report = verify_package(source, jwks)
    sys.stdout.buffer.write(report_bytes(report) + b"\n")
    return report_exit_code(report)


def _usage_error(message):
    print(message, file=sys.stderr)
    print(
        "uso: jornada_ledger_ref.py verify <paquete.zip|carpeta> [--jwks archivo] [--json]\n"
        "     jornada_ledger_ref.py check-vectors <carpeta de vectores>\n"
        "ayuda: jornada_ledger_ref.py --ayuda",
        file=sys.stderr,
    )
    return 2


def main(arguments):
    """The two commands, verify and check-vectors, and the help (-h, --help or --ayuda, alone): usage on standard output and 0. Any other command line
    is usage: why and the short usage on standard error, 2."""
    if len(arguments) == 1 and arguments[0] in HELP_OPTIONS:
        sys.stdout.write(USAGE)
        return 0
    if arguments and arguments[0] == "verify":
        return _verify_command(arguments[1:])
    if not arguments:
        return _usage_error("falta el comando: verify o check-vectors")
    if any(argument in HELP_OPTIONS for argument in arguments):
        return _usage_error(f"{next(argument for argument in arguments if argument in HELP_OPTIONS)} va sola, sin comando ni otras opciones")
    if arguments[0] != "check-vectors":
        return _usage_error(f"comando desconocido: {arguments[0]}")
    if len(arguments) != 2:
        return _usage_error("check-vectors lleva una sola carpeta de vectores")
    directory = Path(arguments[1])
    failures = check_vectors(directory)
    for failure in failures:
        print(f"FAIL {failure}")
    chain = directory / "chain.json"
    if chain.exists():
        spec = json.loads(chain.read_text(encoding="utf-8"))["spec"]
    elif (directory / "verify.json").exists():
        spec = VERIFY_SPEC
    elif (directory / "signature.json").exists():
        spec = SIGNATURE_SPEC
    else:
        spec = f"{PROOF_SPEC} y {MANIFEST_SPEC}"
    print(f"OK: los vectores de {spec} coinciden." if not failures else f"{len(failures)} vector(es) no coinciden.")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

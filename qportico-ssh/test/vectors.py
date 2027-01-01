#!/usr/bin/env python3
"""Trims published test vectors into data/vectors/. Run it only to change what is kept.

Usage: python3 -I vectors.py <sources> <target>. <sources> holds a checkout of
github.com/C2SP/wycheproof (commit cb2308fa39a7451e03405ef4796d62dc9924d82d) and the files
kdf-components-ssh-1.0.json and safePrimes-keyGen-1.0.json from github.com/usnistgov/ACVP-Server
(commit 3adf0837732eab0f801b387692b2db2166687208, gen-val/json-files/*/internalProjection.json).
"""

import json
import pathlib
import sys

# File, fields of a group, fields of a test, how many plain valid tests to keep for each flag.
WYCHEPROOF = [
    ("x25519_test", [], ["public", "private", "shared"], 20),
    ("ecdh_secp256r1_ecpoint_test", [], ["public", "private", "shared"], 8),
    ("ecdh_secp384r1_ecpoint_test", [], ["public", "private", "shared"], 8),
    ("ecdh_secp521r1_ecpoint_test", [], ["public", "private", "shared"], 8),
    ("mlkem_768_test", [], ["seed", "ek", "c", "K"], 4),
    ("ed25519_test", ["publicKey.pk"], ["msg", "sig"], 20),
    ("ecdsa_secp256r1_sha256_p1363_test", ["publicKey.uncompressed"], ["msg", "sig"], 8),
    ("ecdsa_secp384r1_sha384_p1363_test", ["publicKey.uncompressed"], ["msg", "sig"], 8),
    ("ecdsa_secp521r1_sha512_p1363_test", ["publicKey.uncompressed"], ["msg", "sig"], 8),
    ("rsa_signature_2048_sha256_test", ["publicKey.modulus", "publicKey.publicExponent"], ["msg", "sig"], 20),
    ("rsa_signature_4096_sha512_test", ["publicKey.modulus", "publicKey.publicExponent"], ["msg", "sig"], 20),
    ("aes_gcm_test", ["ivSize", "keySize", "tagSize"], ["key", "iv", "aad", "msg", "ct", "tag"], 20),
    ("hmac_sha1_test", ["keySize", "tagSize"], ["key", "msg", "tag"], 20),
    ("hmac_sha256_test", ["keySize", "tagSize"], ["key", "msg", "tag"], 20),
    ("hmac_sha512_test", ["keySize", "tagSize"], ["key", "msg", "tag"], 20),
]

# The invalid RSA signatures differ only in the padding they hold, so each kind is sampled.
SAMPLED = {"rsa_signature_4096_sha512_test": 4, "rsa_signature_2048_sha256_test": 20}


def pick(entry, path):
    for name in path.split("."):
        entry = entry[name]
    return entry


def wanted(name, group):
    """The ciphers use GCM with a 96-bit nonce and whole tags only."""
    if name == "aes_gcm_test":
        return group["ivSize"] == 96 and group["tagSize"] == 128 and group["keySize"] != 192
    return group.get("tagSize") == group.get("keySize") if name.startswith("hmac") else True


def wycheproof(source, name, group_fields, fields, keep):
    kept = {}
    tests = []
    for group in json.loads((source / f"{name}.json").read_text())["testGroups"]:
        if not wanted(name, group):
            continue
        shared = {path.split(".")[-1]: pick(group, path) for path in group_fields if "Size" not in path}
        for test in group["tests"]:
            kind = (test["result"], *test["flags"])
            kept[kind] = kept.get(kind, 0) + 1
            if kept[kind] > (keep if test["result"] == "valid" else SAMPLED.get(name, 1000)):
                continue
            tests.append({"tcId": test["tcId"], "result": test["result"], "flags": test["flags"]}
                         | shared | {field: test[field] for field in fields if field in test})
    return tests


def key_derivation(source):
    fields = ["k", "h", "sessionId", "initialIvClient", "initialIvServer", "encryptionKeyClient",
              "encryptionKeyServer", "integrityKeyClient", "integrityKeyServer"]
    # The first pair needs more key than one SHA-1 result gives; no other pair does.
    pairs = [("AES-256", "SHA-1"), ("AES-128", "SHA2-256"), ("AES-256", "SHA2-256"),
             ("AES-256", "SHA2-384"), ("AES-256", "SHA2-512")]
    return [{"hash": group["hashAlg"]} | {field: test[field] for field in fields}
            for group in json.loads(source.read_text())["testGroups"]
            if (group["cipher"], group["hashAlg"]) in pairs
            for test in group["tests"][:3]]


def safe_primes(source):
    return [{"group": group["safePrimeGroup"], "x": test["x"], "y": test["y"]}
            for group in json.loads(source.read_text())["testGroups"]
            if group["safePrimeGroup"] in ("MODP-2048", "MODP-4096")
            for test in group["tests"][:3]]


def main():
    source, target = map(pathlib.Path, sys.argv[1:])
    files = {name: wycheproof(source / "wycheproof/testvectors_v1", name, *rest) for name, *rest in WYCHEPROOF}
    files["acvp_ssh_kdf"] = key_derivation(source / "kdf-components-ssh-1.0.json")
    files["acvp_safe_primes"] = safe_primes(source / "safePrimes-keyGen-1.0.json")
    target.mkdir(parents=True, exist_ok=True)
    for name, tests in files.items():
        lines = ",\n".join(json.dumps(test, separators=(",", ":")) for test in tests)
        (target / f"{name}.json").write_text(f"[\n{lines}\n]\n", newline="\n")
        print(f"{name}: {len(tests)} tests")


main()

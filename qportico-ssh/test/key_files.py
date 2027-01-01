#!/usr/bin/env python3
"""Makes private keys as ssh-keygen and openssl write them, with mock passphrases:
key_files.json (OpenSSH's format), pem_files.json (openssl) and rsa_keys.json (unusual sizes).

Usage: python3 -I key_files.py <folder>. Needs ssh-keygen and openssl. Each run makes new keys, which
open nothing.
"""

import json
import os
import pathlib
import subprocess
import sys
import tempfile

LONG = "mock passphrase "
CASES = [
    # type, bits, cipher, rounds, passphrase
    ("ed25519", None, None, 0, ""),
    ("ecdsa", 384, None, 0, ""),
    ("rsa", 2048, None, 0, ""),
    ("ed25519", None, "aes256-ctr", 1, "m"),
    ("ed25519", None, "aes256-ctr", 2, (LONG * 5)[:72]),
    ("ed25519", None, "aes256-ctr", 16, (LONG * 5)[:73]),
    ("ed25519", None, "aes256-ctr", 32, (LONG * 13)[:200]),
    ("ed25519", None, "aes256-ctr", 1024, "mock-passphrase"),
    ("ed25519", None, "aes192-ctr", 2, "mock-p\u00e4ss\u20acphrase \U0001f511"),
    ("ed25519", None, "aes128-ctr", 1, "mock-passphrase"),
    ("ed25519", None, "aes256-cbc", 1, "mock-passphrase"),
    ("ed25519", None, "aes192-cbc", 1, "mock-passphrase"),
    ("ed25519", None, "aes128-cbc", 1, "mock-passphrase"),
    ("ed25519", None, "3des-cbc", 1, "mock-passphrase"),
    ("ed25519", None, "aes256-gcm@openssh.com", 1, "mock-passphrase"),
    ("ed25519", None, "aes128-gcm@openssh.com", 1, "mock-passphrase"),
    ("ed25519", None, "chacha20-poly1305@openssh.com", 1, "mock-passphrase"),
    ("ecdsa", 256, "aes256-ctr", 1, "mock-passphrase"),
    ("ecdsa", 384, "aes256-ctr", 1, "mock-passphrase"),
    ("ecdsa", 521, "aes256-gcm@openssh.com", 1, "mock-passphrase"),
    ("rsa", 2048, "aes256-ctr", 1, "mock-passphrase"),
    ("rsa", 3072, "chacha20-poly1305@openssh.com", 1, "mock-passphrase"),
]


def make(folder, kind, bits, cipher, rounds, passphrase):
    key = pathlib.Path(folder, "key")
    for old in (key, key.with_suffix(".pub")):
        old.unlink(missing_ok=True)
    command = ["ssh-keygen", "-q", "-t", kind, "-f", str(key), "-C", "mock comment"]
    command += ["-b", str(bits)] if bits else []
    command += ["-Z", cipher, "-a", str(rounds)] if cipher else []
    # The passphrase comes from a file, so no command line shows it.
    answer = pathlib.Path(folder, "answer")
    answer.write_text(passphrase + "\n", encoding="utf-8")
    ask = pathlib.Path(folder, "ask")
    ask.write_text(f"#!/bin/sh\nexec cat '{answer}'\n")
    ask.chmod(0o700)
    environment = {"PATH": os.environ["PATH"], "HOME": folder, "LC_ALL": "C.UTF-8"}
    environment |= {"SSH_ASKPASS": str(ask), "SSH_ASKPASS_REQUIRE": "force"}
    subprocess.run(command, env=environment, check=True, stdin=subprocess.DEVNULL)
    return {
        "cipher": cipher or "none",
        "rounds": rounds,
        "passphrase": passphrase,
        "file": key.read_text(),
        "publicKey": key.with_suffix(".pub").read_text().strip(),
    }


def openssl(*arguments, data=None):
    return subprocess.run(["openssl", *arguments], input=data, capture_output=True, check=True).stdout


# What openssl adds to encrypt a file; the first word is its command.
PEM = [
    ["pkcs8", "-topk8", "-v2", "aes-128-cbc", "-v2prf", "hmacWithSHA1", "-iter", "3"],
    ["pkcs8", "-topk8", "-v2", "aes-192-cbc", "-v2prf", "hmacWithSHA224", "-iter", "3"],
    ["pkcs8", "-topk8", "-v2", "aes-256-cbc", "-v2prf", "hmacWithSHA256", "-iter", "3"],
    ["pkcs8", "-topk8", "-v2", "aes-256-cbc", "-v2prf", "hmacWithSHA384", "-iter", "3"],
    ["pkcs8", "-topk8", "-v2", "aes-256-cbc", "-v2prf", "hmacWithSHA512", "-iter", "3"],
    ["pkcs8", "-topk8", "-v2", "des3", "-iter", "3"],
    ["pkcs8", "-topk8", "-v1", "PBE-SHA1-3DES", "-iter", "3"],
    ["pkcs8", "-topk8", "-v1", "PBE-MD5-DES", "-iter", "3", "-provider", "legacy", "-provider", "default"],
    ["ec", "-aes128"],
    ["ec", "-aes192"],
    ["ec", "-aes256"],
    ["ec", "-des3"],
]


def make_pem(folder, arguments):
    key = f"{folder}/plain.pem"
    openssl("ecparam", "-name", "prime256v1", "-genkey", "-noout", "-out", key)
    passphrase = "mock-p\u00e4ssphrase"
    answer = pathlib.Path(folder, "answer")
    answer.write_text(passphrase + "\n", encoding="utf-8")
    text = openssl(*arguments, "-in", key, "-passout", f"file:{answer}").decode()
    public = openssl("ec", "-in", key, "-pubout", "-outform", "DER")
    return {
        "arguments": " ".join(arguments),
        "passphrase": passphrase,
        "file": text,
        "point": public[-65:].hex(),
    }


def make_rsa(bits):
    return {"bits": bits, "file": openssl("genrsa", str(bits)).decode()}


def write(target, name, tests):
    lines = ",\n".join(json.dumps(test, separators=(",", ":")) for test in tests)
    pathlib.Path(target, name).write_text(f"[\n{lines}\n]\n", newline="\n")


def main():
    with tempfile.TemporaryDirectory() as folder:
        write(sys.argv[1], "key_files.json", [make(folder, *case) for case in CASES])
        write(sys.argv[1], "pem_files.json", [make_pem(folder, each) for each in PEM])
    write(sys.argv[1], "rsa_keys.json", [make_rsa(bits) for bits in (1032, 2040, 2047, 2050, 3000)])


main()

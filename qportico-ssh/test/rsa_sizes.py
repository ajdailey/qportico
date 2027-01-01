#!/usr/bin/env python3
"""Makes data/vectors/rsa_sizes.json: signatures by RSA keys of sizes that not every system can generate.

Usage: python3 -I rsa_sizes.py <target>. Needs openssl. Each run makes new keys and drops their private
half. Run it only to change the sizes.
"""

import json
import pathlib
import subprocess
import sys
import tempfile

SIZES = [1032, 2040, 2047, 2050, 3000]


def openssl(*arguments, data=None):
    return subprocess.run(["openssl", *arguments], input=data, capture_output=True, check=True).stdout


def main():
    tests = []
    with tempfile.TemporaryDirectory() as folder:
        for bits in SIZES:
            key = f"{folder}/{bits}.pem"
            openssl("genrsa", "-out", key, str(bits))
            modulus = openssl("rsa", "-in", key, "-noout", "-modulus").decode().strip().split("=")[1].lower()
            modulus = modulus.zfill(len(modulus) + len(modulus) % 2)
            message = f"mock exchange hash {bits}".encode()
            test = {"bits": bits, "modulus": modulus, "publicExponent": "010001", "msg": message.hex()}
            for digest in ("sha256", "sha512"):
                test[digest] = openssl("dgst", f"-{digest}", "-sign", key, data=message).hex()
            tests.append(test)
    lines = ",\n".join(json.dumps(test, separators=(",", ":")) for test in tests)
    pathlib.Path(sys.argv[1]).write_text(f"[\n{lines}\n]\n", newline="\n")


main()

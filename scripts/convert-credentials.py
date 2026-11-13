"""Convert legacy account.auth/account.key pairs to private account.json files in place.

Requires Python 3 and cryptography. Dry-run by default; --apply writes JSON without
deleting or modifying the original pair. Credential contents are never printed.
"""

import argparse
import base64
import json
import os
from pathlib import Path
import stat
import sys
import tempfile

from cryptography.hazmat.primitives.ciphers.aead import AESGCM


def canonical(data):
    fields = {k.lower(): v for k, v in data.items()}
    names = ("nonce", "capturedUtc", "host", "port", "clientVersion", "connectRequestBase64",
             "protocolVersion1", "protocolVersion2", "protocolVersion3")
    result = {name: fields.get(name.lower(), 0 if name.startswith("protocolVersion") else "") for name in names}
    if not all(isinstance(result[name], str) for name in ("nonce", "capturedUtc", "host", "clientVersion", "connectRequestBase64")):
        raise ValueError("invalid string field")
    if not result["host"].strip() or not result["clientVersion"].strip():
        raise ValueError("missing endpoint/version")
    if type(result["port"]) is not int or not 1 <= result["port"] <= 65535:
        raise ValueError("invalid port")
    for name in names[-3:]:
        if type(result[name]) is not int or not 0 <= result[name] <= 255:
            raise ValueError("invalid protocol version")
    if not 1 <= len(base64.b64decode(result["connectRequestBase64"], validate=True)) <= 65536:
        raise ValueError("invalid connect request size")
    return result


def read_pair(auth):
    key = auth.with_suffix(".key")
    if auth.is_symlink() or key.is_symlink():
        raise ValueError("symlink credential refused")
    envelope, secret = auth.read_bytes(), key.read_bytes()
    if not 33 <= len(envelope) <= 131072 or envelope[:5] != b"APSC1" or len(secret) != 32:
        raise ValueError("invalid legacy file format")
    plain = AESGCM(secret).decrypt(envelope[5:17], envelope[33:] + envelope[17:33], b"APSC1")
    return canonical(json.loads(plain))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--apply", action="store_true", help="write account.json; keep legacy files")
    args = parser.parse_args()
    root = args.directory.resolve(strict=True)
    prepared = []
    for auth in sorted(root.rglob("account.auth")):
        # Do not follow credential directories pointing outside this private root.
        auth.resolve(strict=True).relative_to(root)
        data = read_pair(auth)
        target = auth.with_suffix(".json")
        if target.is_symlink():
            raise ValueError("symlink destination refused")
        if target.exists():
            if canonical(json.loads(target.read_bytes())) != data:
                raise ValueError("existing JSON differs; no files overwritten")
        else:
            prepared.append((target, data))
    if not args.apply:
        print(f"Dry run: {len(prepared)} credential file(s) ready; originals will be kept.")
        return
    # Restrict the private mount root as well as each newly written file.
    root.chmod(stat.S_IRWXU)
    for target, data in prepared:
        fd, temp = tempfile.mkstemp(prefix=".credential-", suffix=".tmp", dir=target.parent)
        try:
            with os.fdopen(fd, "w", encoding="utf-8") as stream:
                json.dump(data, stream, ensure_ascii=False, indent=2)
                stream.write("\n")
                stream.flush()
                os.fsync(stream.fileno())
            # Atomic no-overwrite publication, even if another process creates JSON meanwhile.
            os.link(temp, target)
            target.chmod(stat.S_IRUSR | stat.S_IWUSR)
            print(f"Created: {target.relative_to(root)} (0600)")
        finally:
            os.unlink(temp)
    print(f"Converted {len(prepared)} file(s); legacy auth/key files retained.")


if __name__ == "__main__":
    try:
        main()
    except Exception:
        # Library exceptions can carry input fragments. Do not print them or a traceback.
        print("Conversion refused or failed. Check file pairing, format, destination and permissions; no credential contents were logged.", file=sys.stderr)
        sys.exit(1)

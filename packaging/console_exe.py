#!/usr/bin/env python3
"""OgiveSelfTest.exe: a copy of Ogive.exe that Windows starts as a console program.

Ogive.exe is a window program (PE subsystem 2): started from cmd.exe or over ssh, cmd does not wait for it and its
output and exit code are lost. The copy differs in one field only, the PE subsystem (3, console), so cmd waits, the
report is printed as it runs, and %ERRORLEVEL% is the self-test's result. Ogive sees its own name and runs the
self-test (src/Ogive/SelfTest).

    python3 console_exe.py <folder with Ogive.exe>

Run it before signing: changing a field breaks an Authenticode signature, so a signed Ogive.exe is refused (sign
both programs afterwards). OgiveSelfTest.exe in the folder is written over.
"""
import struct
import sys
from pathlib import Path

WINDOW, CONSOLE = 2, 3


def subsystem_offset(data: bytes) -> int:
    if data[:2] != b"MZ":
        raise ValueError("not a Windows program (no MZ header)")
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        raise ValueError("not a Windows program (no PE header)")
    optional = pe + 24
    if struct.unpack_from("<H", data, optional)[0] not in (0x10B, 0x20B):
        raise ValueError("unknown optional header")
    return optional + 68


def signed(data: bytes) -> bool:
    """True when the program carries an Authenticode signature (data directory 4, the certificate table)."""
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    optional = pe + 24
    directories = optional + (96 if struct.unpack_from("<H", data, optional)[0] == 0x10B else 112)
    count = struct.unpack_from("<I", data, directories - 4)[0]
    if count <= 4:
        return False
    address, size = struct.unpack_from("<II", data, directories + 4 * 8)
    return address != 0 or size != 0


def make(folder: Path) -> Path:
    source, target = folder / "Ogive.exe", folder / "OgiveSelfTest.exe"
    data = bytearray(source.read_bytes())
    at = subsystem_offset(data)
    if signed(data):
        raise ValueError("Ogive.exe is signed: make the console copy before signing, then sign both")
    now = struct.unpack_from("<H", data, at)[0]
    if now != WINDOW:
        raise ValueError(f"Ogive.exe has subsystem {now}, expected {WINDOW} (a window program)")
    struct.pack_into("<H", data, at, CONSOLE)
    target.write_bytes(data)   # an OgiveSelfTest.exe already there is written over
    return target


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    try:
        print(make(Path(sys.argv[1])))
    except (OSError, ValueError) as e:
        sys.exit(f"console_exe: {e}")

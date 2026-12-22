"""Starting xemu, checking its setup, and describing it for a recording's manifest."""

import hashlib
import json
import os
import platform
import re
import subprocess
import time
import tomllib
from functools import cache
from pathlib import Path
from typing import Any


def default_config() -> Path:
    """Where xemu keeps its configuration unless told otherwise."""
    return Path(os.environ["APPDATA"]) / "xemu" / "xemu" / "xemu.toml"


def load_config(path: Path) -> dict[str, Any]:
    """Reads an xemu configuration file."""
    with path.open("rb") as handle:
        return tomllib.load(handle)


def derived_config(config: Path, storage: Path) -> Path:
    """Writes ``config`` with its storage image changed to ``storage``, beside ``storage``, and returns the new file.

    xemu takes no storage path on its command line, so a run on another image needs a configuration of its own. Only
    the ``hdd_path`` line changes, so the file is the instance's in every other byte; the result is read back to prove
    it.

    Raises:
        ValueError: ``config`` doesn't have exactly one ``hdd_path`` line, or the result reads as more than that change.
    """
    text = config.read_text(encoding="utf-8")
    line = re.compile(r"^hdd_path\s*=.*$", re.MULTILINE)
    if len(line.findall(text)) != 1:
        raise ValueError(f"{config} has no single hdd_path line to change")
    derived = line.sub(lambda _: f"hdd_path = {json.dumps(str(storage))}", text)
    original, changed = tomllib.loads(text), tomllib.loads(derived)
    files = changed.get("sys", {}).get("files", {})
    if files.get("hdd_path") != str(storage):
        raise ValueError(f"{config}'s hdd_path isn't in [sys.files]")
    files["hdd_path"] = original["sys"]["files"]["hdd_path"]
    if changed != original:
        raise ValueError(f"changing {config}'s hdd_path changed more than that line")
    path = storage.parent / "xemu.toml"
    path.write_text(derived, encoding="utf-8")
    return path


def running_xemu() -> list[str]:
    """The ids of the xemu processes that are running."""
    listing = subprocess.run(
        ["tasklist", "/FI", "IMAGENAME eq xemu.exe", "/FO", "CSV", "/NH"], capture_output=True, text=True, check=True
    ).stdout
    return [line.split(",")[1].strip('"') for line in listing.splitlines() if line.lower().startswith('"xemu.exe"')]


def preconditions(config: dict[str, Any], running: list[str]) -> list[str]:
    """What stops a recording from starting, as messages; empty when it can.

    Args:
        config: The xemu configuration the run will use.
        running: The xemu processes already running, which would hold the storage image.
    """
    failures = []
    if not config.get("input", {}).get("bindings", {}).get("port1"):
        failures.append("no controller is bound to port 1 in xemu")
    if running:
        image = Path(config.get("sys", {}).get("files", {}).get("hdd_path", "")).name or "the storage image"
        failures.append(f"xemu is already running (process {', '.join(running)}), and holds the storage image {image}")
    return failures


def file_sha256(path: Path) -> str:
    """A file's SHA-256, read in 8 MiB chunks."""
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        while chunk := handle.read(1 << 23):
            digest.update(chunk)
    return digest.hexdigest()


def parse_banner(text: str) -> dict[str, str]:
    """The version, commit and date xemu prints when it starts."""
    found = {}
    for line in text.splitlines():
        key, _, value = line.partition(": ")
        if key in ("xemu_version", "xemu_commit", "xemu_date"):
            found[key.removeprefix("xemu_")] = value.strip()
    return found


def _file_state(path: Path) -> tuple[Path, int, int]:
    """What tells one version of a file from the next without reading it: its path, size and time of change."""
    stat = path.stat()
    return path, stat.st_size, stat.st_mtime_ns


@cache
def _sha256_of(path: Path, _size: int, _modified: int) -> str:
    return file_sha256(path)


def describe(exe: Path | None, output: str, config_path: Path, gdb_version: str) -> dict[str, Any]:
    """What a manifest records of the emulator, its configuration, the disc and the host.

    The emulator and the disc are hashed once for each version of their files, since a queue describes both at every
    restart.

    Args:
        exe: The emulator's executable, or ``None`` for a recording that attaches to a running one, which leaves out its
            version and hash.
        output: What the emulator has printed since it started, which begins with its version.
        config_path: The configuration it runs with.
        gdb_version: The version of the gdb that hosts the harness.
    """
    config = load_config(config_path)
    files = config.get("sys", {}).get("files", {})
    disc, storage = Path(files.get("dvd_path", "")), Path(files.get("hdd_path", ""))
    return {
        "emulator": {
            "name": "xemu",
            **({**parse_banner(output), "executable_sha256": _sha256_of(*_file_state(exe))} if exe else {}),
            "config_sha256": file_sha256(config_path),
            "controller": config.get("input", {}).get("bindings", {}).get("port1"),
        },
        "disc": {"image": disc.name, "image_sha256": _sha256_of(*_file_state(disc))} if disc.is_file() else {},
        "storage": {"image": storage.name, "bytes": storage.stat().st_size} if storage.is_file() else {},
        "gdb": gdb_version,
        "host": platform.platform(),
    }


def dump_command(address: int, length: int, path: Path) -> str:
    """The gdb command that has the emulator write guest memory to ``path``.

    Raises ``ValueError`` for a path that would end the command's quoted argument or its line.
    """
    name = path.as_posix()
    if not name.isprintable() or '"' in name or "\\" in name:
        raise ValueError(f"the emulator can't write to {name!r}")
    return f'monitor memsave {address:#x} {length:#x} "{name}"'


def launch_command(exe: Path, config_path: Path, port: int) -> str:
    """The command line that runs xemu held at reset with its debugger stub on ``port``, under ``cmd.exe``."""
    xemu = f'"{exe}" -config_path "{config_path}" -gdb tcp::{port} -S'
    return f'cmd.exe /s /c "{xemu}"'


def launch(exe: Path, config_path: Path, port: int, log: Path) -> subprocess.Popen[bytes]:
    """Starts xemu held at reset with its debugger stub on ``port``, in a console of its own.

    xemu attaches to its parent's console on startup, so the process that starts it must have a console that is not
    gdb's: ``cmd.exe`` gets a new one, with no window, and xemu takes it. Started from gdb directly, xemu would
    share gdb's console, and a Ctrl-C meant for gdb would close it. Its output goes to ``log``. Stop it with
    :func:`stop`.
    """
    flags = subprocess.CREATE_NEW_PROCESS_GROUP | subprocess.CREATE_NO_WINDOW  # type: ignore[attr-defined]
    with log.open("wb") as output:
        return subprocess.Popen(
            launch_command(exe, config_path, port), stdout=output, stderr=subprocess.STDOUT, creationflags=flags
        )


def stop(process: subprocess.Popen[bytes], timeout: float = 60.0) -> None:
    """Closes the xemu that :func:`launch` started and the ``cmd.exe`` around it, and waits for both to exit.

    xemu can outlive its ``cmd.exe`` by a moment, and holds its storage image until it is gone.

    Raises:
        TimeoutError: xemu is still running after ``timeout`` seconds.
    """
    deadline = time.monotonic() + timeout
    killed = subprocess.run(
        ["taskkill", "/T", "/F", "/PID", str(process.pid)], capture_output=True, text=True, check=False
    ).stdout
    process.wait(timeout=timeout)
    closing = set(re.findall(r"\d+", killed))
    while closing & set(running_xemu()):
        if time.monotonic() > deadline:
            raise TimeoutError(f"xemu is still running {timeout:.0f} seconds after it was closed")
        time.sleep(0.1)

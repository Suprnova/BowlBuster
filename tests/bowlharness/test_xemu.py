import subprocess
from pathlib import Path
from typing import Any

import pytest

from bowlharness.backends import xemu
from bowlharness.backends.xemu import describe, launch_command, load_config, parse_banner, preconditions

BOUND = {"input": {"bindings": {"port1": "0300fa67"}}}


def test_a_bound_controller_and_no_running_xemu_pass() -> None:
    assert preconditions(BOUND, []) == []


def test_an_unbound_controller_fails_naming_port_1() -> None:
    assert "port 1" in preconditions({"input": {"bindings": {"port1_driver": "usb-xbox-gamepad"}}}, [])[0]


def test_a_running_xemu_fails_naming_its_process() -> None:
    failures = preconditions(BOUND, ["4242"])

    assert len(failures) == 1 and "4242" in failures[0]


def test_every_failure_is_reported() -> None:
    assert len(preconditions({}, ["1"])) == 2


def test_the_banner_gives_the_version_commit_and_date() -> None:
    banner = "xemu_version: 0.8.139\nxemu_commit: aa54c34\nxemu_date: Wed Oct 21\nnvapi: Saved settings\n"

    assert parse_banner(banner) == {"version": "0.8.139", "commit": "aa54c34", "date": "Wed Oct 21"}


def test_a_configuration_is_read_from_its_file(tmp_path: Path) -> None:
    path = tmp_path / "xemu.toml"
    path.write_text("[input.bindings]\nport1 = 'abc'\n", encoding="utf-8")

    assert load_config(path)["input"]["bindings"]["port1"] == "abc"


def test_xemu_is_started_under_a_cmd_that_keeps_quoted_paths_whole() -> None:
    command = launch_command(Path(r"C:\Program Files\xemu\xemu.exe"), Path(r"D:\my games\xemu.toml"), 2345)

    expected = (
        r'cmd.exe /s /c ""C:\Program Files\xemu\xemu.exe" -config_path "D:\my games\xemu.toml" -gdb tcp::2345 -S"'
    )
    assert command == expected


def test_a_running_xemu_fails_naming_the_storage_image() -> None:
    config = {**BOUND, "sys": {"files": {"hdd_path": "D:/Games/xemu/inst3/xbox_hdd.qcow2"}}}

    assert preconditions(config, ["4242"])[0].endswith("holds the storage image xbox_hdd.qcow2")


@pytest.fixture
def reads(monkeypatch: pytest.MonkeyPatch) -> list[str]:
    """The files hashed, by name, and ``-version`` for each time the emulator is asked for its version."""
    done: list[str] = []
    file_sha256 = xemu.file_sha256

    def hashed(path: Path) -> str:
        done.append(path.name)
        return file_sha256(path)

    def run(command: list[str], **_: Any) -> subprocess.CompletedProcess[str]:
        done.append(command[1])
        return subprocess.CompletedProcess(command, 0, "", "xemu_version: 0.8.139\n")

    monkeypatch.setattr(xemu, "file_sha256", hashed)
    monkeypatch.setattr(xemu.subprocess, "run", run)
    return done


def setup_files(folder: Path) -> tuple[Path, Path, Path]:
    """An emulator, a disc and a configuration that names the disc."""
    exe, disc, config = folder / "xemu.exe", folder / "disc.iso", folder / "xemu.toml"
    exe.write_bytes(b"emulator")
    disc.write_bytes(b"disc")
    config.write_text(f"[sys.files]\ndvd_path = '{disc}'\nhdd_path = 'own.qcow2'\n", encoding="utf-8")
    return exe, disc, config


def test_describing_another_configuration_reads_the_emulator_and_the_disc_once(
    tmp_path: Path, reads: list[str]
) -> None:
    exe, _, config = setup_files(tmp_path)
    first = describe(exe, config, "gdb")
    config.write_text(config.read_text(encoding="utf-8").replace("own", "save"), encoding="utf-8")

    second = describe(exe, config, "gdb")

    assert sorted(reads) == ["-version", "disc.iso", "xemu.exe", "xemu.toml", "xemu.toml"]
    assert second["disc"] == first["disc"]
    assert second["emulator"]["version"] == "0.8.139"
    assert second["emulator"]["config_sha256"] != first["emulator"]["config_sha256"]


def test_a_changed_disc_is_hashed_again(tmp_path: Path, reads: list[str]) -> None:
    exe, disc, config = setup_files(tmp_path)
    first = describe(exe, config, "gdb")
    disc.write_bytes(b"another disc")

    second = describe(exe, config, "gdb")

    assert reads.count("disc.iso") == 2
    assert second["disc"]["image_sha256"] != first["disc"]["image_sha256"]

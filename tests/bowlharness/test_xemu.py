import subprocess
from pathlib import Path
from unittest.mock import Mock

import pytest

from bowlharness.backends import xemu
from bowlharness.backends.xemu import describe, dump_command, launch_command, load_config, parse_banner, preconditions

BANNER = "xemu_version: 0.8.139\nxemu_commit: aa54c34\nxemu_date: Wed Oct 21\nnvapi: Saved settings\n"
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
    assert parse_banner(BANNER) == {"version": "0.8.139", "commit": "aa54c34", "date": "Wed Oct 21"}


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
    """The files hashed, by name."""
    done: list[str] = []
    file_sha256 = xemu.file_sha256

    def hashed(path: Path) -> str:
        done.append(path.name)
        return file_sha256(path)

    monkeypatch.setattr(xemu, "file_sha256", hashed)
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
    first = describe(exe, BANNER, config, "gdb")
    config.write_text(config.read_text(encoding="utf-8").replace("own", "save"), encoding="utf-8")

    second = describe(exe, BANNER, config, "gdb")

    assert sorted(reads) == ["disc.iso", "xemu.exe", "xemu.toml", "xemu.toml"]
    assert second["disc"] == first["disc"]
    assert second["emulator"]["version"] == "0.8.139"
    assert second["emulator"]["config_sha256"] != first["emulator"]["config_sha256"]


def test_a_changed_disc_is_hashed_again(tmp_path: Path, reads: list[str]) -> None:
    exe, disc, config = setup_files(tmp_path)
    first = describe(exe, BANNER, config, "gdb")
    disc.write_bytes(b"another disc")

    second = describe(exe, BANNER, config, "gdb")

    assert reads.count("disc.iso") == 2
    assert second["disc"]["image_sha256"] != first["disc"]["image_sha256"]


def test_an_emulator_attached_to_has_no_version_or_hash(tmp_path: Path) -> None:
    _, _, config = setup_files(tmp_path)

    assert describe(None, "", config, "gdb")["emulator"].keys() == {"name", "config_sha256", "controller"}


@pytest.fixture
def closing(monkeypatch: pytest.MonkeyPatch) -> list[list[str]]:
    """The xemu processes each look finds running, the last repeated, after 100 and its child 200 are killed."""
    looks: list[list[str]] = []
    killed = "SUCCESS: The process with PID 200 (child process of PID 100) has been terminated.\n"
    monkeypatch.setattr(xemu.subprocess, "run", lambda *_, **__: subprocess.CompletedProcess([], 0, stdout=killed))
    monkeypatch.setattr(xemu, "running_xemu", lambda: looks.pop(0) if len(looks) > 1 else looks[0])
    monkeypatch.setattr(xemu.time, "sleep", lambda _: None)
    return looks


def test_stopping_xemu_waits_until_it_is_gone(closing: list[list[str]]) -> None:
    closing.extend([["200"], ["200"], []])

    xemu.stop(Mock(pid=100))

    assert closing == [[]]


def test_stopping_xemu_leaves_another_one_running(closing: list[list[str]]) -> None:
    closing.append(["300"])

    xemu.stop(Mock(pid=100))

    assert closing == [["300"]]


def test_an_xemu_that_never_exits_fails(closing: list[list[str]]) -> None:
    closing.append(["200"])

    with pytest.raises(TimeoutError, match="still running"):
        xemu.stop(Mock(pid=100), timeout=0.01)


def test_a_dumps_path_is_one_quoted_argument() -> None:
    command = dump_command(0x5C0030, 0x100, Path("D:/my games/r1-a1/heap0.bin"))

    assert command == 'monitor memsave 0x5c0030 0x100 "D:/my games/r1-a1/heap0.bin"'


@pytest.mark.parametrize("name", ["run\necho injected", "run\r", 'run" extra', "run\0"])
def test_a_dumps_path_that_would_end_its_argument_is_refused(name: str) -> None:
    with pytest.raises(ValueError, match="the emulator can't write to"):
        dump_command(0x5C0030, 0x100, Path(name))

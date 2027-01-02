import struct
from dataclasses import replace
from pathlib import Path
from typing import Any

from scripted import SCENE_OBJECT, ScriptedGame
from support import FAST, drive, driven_events, level, polls
from test_landing import trip

from bowlharness.driving.request import Request, parse_request

PROFILE = replace(FAST, objects=replace(FAST.objects, lookup_count=4))
OBJECTS = PROFILE.objects
ARRAY, COUNTER, TIMER, PICKUP, TABLE = 0x5100, 0x5200, 0x5300, 0x5400, 0x5D00
COUNTER_TYPE, TIMER_TYPE, PICKUP_TYPE = 0x16, 0x0E, 0x04
BASES = {COUNTER: (COUNTER_TYPE, 0xC1), TIMER: (TIMER_TYPE, 0xC2), PICKUP: (PICKUP_TYPE, 0xC3)}
COUNT = 0x18


def dword(value: int) -> bytes:
    return struct.pack("<I", value)


def scene() -> dict[int, bytes]:
    """A scene with a counter, a timer and a pickup, each in the lookup table too."""
    memory = {
        PROFILE.globals.scene_pointer: dword(SCENE_OBJECT),
        SCENE_OBJECT + OBJECTS.base_count: dword(len(BASES)),
        SCENE_OBJECT + OBJECTS.base_array: dword(ARRAY),
        ARRAY: struct.pack("<3I", *BASES),
        OBJECTS.lookup: dword(TABLE),
        TABLE: struct.pack("<8I", 0, 0, 0xC1, COUNTER, 0xC2, TIMER, 0xC3, PICKUP),
    }
    sizes = dict(OBJECTS.sizes)
    for address, (kind, base_id) in BASES.items():
        data = bytearray(sizes[kind])
        struct.pack_into("<I", data, OBJECTS.base_id, base_id)
        data[OBJECTS.base_type] = kind
        memory[address] = bytes(data)
    return memory


def request(kind: str = "control", render: int = 5, **changes: Any) -> Request:
    document = {
        "schema_version": 4,
        "request_id": "changes-1",
        "kind": kind,
        "start": {"from": "booted"},
        "steps": [
            {"scene": "ORIG"},
            {"scene": "TARG", "menu": {"world": 2, "slot": 1}},
            {"scene": "EXIT", "menu": {"world": 3, "slot": 1}},
        ],
        "tests": [{"step": 1}],
        "windows": {
            "render": {"unit": "guest-frames", "value": render},
            "reset": {"unit": "guest-frames", "value": 10},
        },
    }
    return parse_request(document | changes, PROFILE)


def at_target() -> ScriptedGame:
    game = ScriptedGame(PROFILE)
    game.menu_scenes({(0, 0): "ORIG", (1, 0): "TARG", (2, 0): "EXIT"})
    level(game, "ORIG", 1)
    trip(game, (1, 0), "TARG", 2, "ORIG")
    game.players_done(scene())
    game.pad_poll()
    return game


def write(game: ScriptedGame, memory: dict[int, bytes]) -> None:
    """The guest changing memory during play."""
    game.drawn(memory)


def run(game: ScriptedGame, directory: Path, asked: Request) -> dict[str, dict[str, Any]]:
    """Drives the game out to its exit and gives the changes logged, by stretch."""
    polls(game, 40)
    trip(game, (2, 0), "EXIT", 3, "TARG")
    game.players_done()
    polls(game, 12)
    drive(game, directory, asked)
    return {row["at"]: row for row in driven_events(directory) if row["event"] == "changes"}


def test_a_changed_word_is_listed_with_its_object_and_an_unchanged_object_is_not(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    write(game, {COUNTER + COUNT: dword(7)})

    changes = run(game, tmp_path, request())

    assert changes["render"]["objects"] == [{"type": COUNTER_TYPE, "id": 0xC1, "offset": COUNT, "old": 0, "new": 7}]
    assert (changes["render"]["lookup"], changes["render"]["counter"]) == ([], 2)
    assert list(changes) == ["render"]


def test_each_stretch_lists_only_its_own_changes(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    write(game, {COUNTER + COUNT: dword(1)})
    game.reset()
    game.reset_done({COUNTER + COUNT: dword(2)})
    write(game, {COUNTER + COUNT: dword(3)})

    changes = run(game, tmp_path, request(render=50))

    values = {at: [(word["old"], word["new"]) for word in row["objects"]] for at, row in changes.items()}
    assert values == {"render": [(0, 1)], "reset": [(1, 2)], "after-reset": [(2, 3)]}


def test_an_object_whose_header_is_overwritten_keeps_its_first_type_and_id(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    write(game, {COUNTER + OBJECTS.base_id: dword(0x40833333), COUNTER + OBJECTS.base_type: bytes([0x33])})
    game.reset()
    game.reset_done({COUNTER + COUNT: dword(2)})

    changes = run(game, tmp_path, request(render=50))

    words = [
        (word["type"], word["id"], word["offset"]) for at in ("render", "reset") for word in changes[at]["objects"]
    ]
    assert words == [
        (COUNTER_TYPE, 0xC1, OBJECTS.base_id),
        (COUNTER_TYPE, 0xC1, OBJECTS.base_type),
        (COUNTER_TYPE, 0xC1, COUNT),
    ]


def test_a_lookup_dropped_at_the_first_draw_is_a_change_of_the_render_window(tmp_path: Path) -> None:
    injection = {"target": {"lookup": {"id": "0x000000C2", "offset": -0x34}}, "words": [0x38]}
    game = at_target()
    game.drawn()

    changes = run(game, tmp_path, request("inject", tests=[{"step": 1, "injections": [injection]}]))

    assert changes["render"]["lookup"] == [{"entry": 2, "id": 0xC2, "offset": 4, "old": TIMER, "new": 0}]


def test_a_request_can_name_the_types_it_compares(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    write(game, {COUNTER + COUNT: dword(7), PICKUP + 0x2A4: dword(5)})

    changes = run(game, tmp_path, request(compare=[PICKUP_TYPE]))

    assert [(word["id"], word["offset"]) for word in changes["render"]["objects"]] == [(0xC3, 0x2A4)]


def test_only_the_first_reset_is_compared(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    for count in (1, 2):
        game.reset()
        game.reset_done({COUNTER + COUNT: dword(count)})
        polls(game, 2)

    run(game, tmp_path, request(render=50))

    logged = [row["at"] for row in driven_events(tmp_path) if row["event"] == "changes"]
    assert logged == ["render", "reset", "after-reset"]


def test_a_crash_keeps_the_stretches_before_it(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.reset()
    game.bugcheck("KeBugCheckEx", 0x1E, 0xC0000005, 0x182BC5, 1, 0x41414140)

    drive(game, tmp_path, request(render=50))

    assert [row["at"] for row in driven_events(tmp_path) if row["event"] == "changes"] == ["render"]


def test_objects_that_cant_be_read_give_null_and_drop_no_event(tmp_path: Path) -> None:
    game = at_target()
    game.drawn({PROFILE.globals.scene_pointer: dword(0xDEAD0000)})

    changes = run(game, tmp_path, request())

    assert (changes["render"]["objects"], changes["render"]["lookup"]) == (None, None)

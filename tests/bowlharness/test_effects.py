import struct
from pathlib import Path
from typing import Any

from scripted import SCENE_OBJECT, ScriptedGame
from support import drive, driven_events, polls, record
from test_stages import at_target, placer, request, to_exit

from bowlharness.profiles import XBOX_NTSC_U

OBJECTS, CHALLENGES, GLOBALS = XBOX_NTSC_U.objects, XBOX_NTSC_U.challenges, XBOX_NTSC_U.globals
ARRAY, TIMER, BOX, OTHER = 0x5100, 0x5200, 0x5300, 0x5400
TIMER_ID, OTHER_ID, BOX_ID = 0x1A2B3C4D, 0x5E6F7081, 0x0000BEEF
LOAD = CHALLENGES.saved_state_return


def dword(value: int) -> bytes:
    return struct.pack("<I", value)


def scene(state: int, best: int) -> dict[int, bytes]:
    """A scene whose base array holds nothing, a base of another type, a task box and a race timer."""
    bases = [
        (OTHER, OTHER_ID, CHALLENGES.race_timer + 1),
        (BOX, BOX_ID, CHALLENGES.task_box),
        (TIMER, TIMER_ID, CHALLENGES.race_timer),
    ]
    memory = {
        GLOBALS.scene_pointer: dword(SCENE_OBJECT),
        SCENE_OBJECT + OBJECTS.base_count: dword(4),
        SCENE_OBJECT + OBJECTS.base_array: dword(ARRAY),
        ARRAY: struct.pack("<4I", 0, OTHER, BOX, TIMER),
        BOX + CHALLENGES.task_box_state: struct.pack("<i", state),
        TIMER + CHALLENGES.race_timer_best: dword(best),
    }
    for address, base_id, kind in bases:
        memory |= {address + OBJECTS.base_id: dword(base_id), address + OBJECTS.base_type: bytes([kind])}
    return memory


def logged(events: list[dict[str, Any]], event: str) -> list[dict[str, Any]]:
    return [entry for entry in events if entry["event"] == event]


def test_a_task_box_state_says_whether_the_save_or_play_set_it(tmp_path: Path) -> None:
    game = ScriptedGame()
    game.scene_init("ORIG", 2)
    game.task_box(BOX_ID, 0x40, LOAD)
    game.task_box(BOX_ID, 3, 0x28ABF)

    events, _, _ = record(game, tmp_path)

    boxes = [(box["id"], box["counter"], box["state"], box["saved"]) for box in logged(events, "task_box")]
    assert boxes == [(BOX_ID, 2, 0x40, True), (BOX_ID, 2, 3, False)]


def test_task_boxes_and_race_timers_are_read_around_every_reset(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.stale_write()
    for before, after in ((scene(2, 0x47000000), scene(-1, 0)), (scene(-1, 0), scene(1, 7))):
        game.reset(before)
        game.reset_done(after)
        polls(game, 3)
    polls(game, 40)

    drive(to_exit(game), tmp_path, request(), placer())

    rows = [row for row in logged(driven_events(tmp_path), "challenges") if row["at"].startswith("reset")]
    assert [(row["at"], row["task_boxes"], row["race_timers"]) for row in rows] == [
        (at, [{"id": BOX_ID, "state": state}], [{"id": TIMER_ID, "best": best}])
        for at, state, best in (
            ("reset", 2, 0x47000000),
            ("reset_done", -1, 0),
            ("reset", -1, 0),
            ("reset_done", 1, 7),
        )
    ]
    assert {row["counter"] for row in rows} == {2}


def test_task_boxes_are_read_at_each_load_and_as_the_scene_is_left(tmp_path: Path) -> None:
    game = at_target()
    game.drawn(scene(3, 0))
    game.stale_write()
    polls(game, 40)

    drive(to_exit(game), tmp_path, request(), placer())

    rows = [row for row in logged(driven_events(tmp_path), "challenges") if row["counter"] == 2]
    assert [(row["at"], row["task_boxes"]) for row in rows] == [
        ("load", None),
        ("scene_exit", [{"id": BOX_ID, "state": 3}]),
    ]


def test_objects_that_cant_be_read_drop_no_event(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.stale_write()
    polls(game, 40)

    _, manifest = drive(to_exit(game), tmp_path, request(), placer())

    rows = logged(driven_events(tmp_path), "challenges")
    assert rows and all(row["task_boxes"] is None and row["race_timers"] is None for row in rows)
    assert manifest["events_dropped"] == 0


def test_the_counts_are_read_at_each_load_and_as_each_window_closes(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.stale_write()
    polls(game, 2)
    game.watch(GLOBALS.token_count, 1)
    game.reset()
    game.reset_done()
    game.watch(GLOBALS.manliness_count, 500)
    polls(game, 40)

    drive(to_exit(game), tmp_path, request(render=50), placer())

    events = driven_events(tmp_path)
    counts = [(row["counter"], row["at"], row["tokens"], row["manliness"]) for row in logged(events, "counts")]
    assert counts == [
        (1, "load", 0, 0),
        (2, "load", 0, 0),
        (2, "render", 1, 0),
        (2, "reset", 1, 500),
        (3, "load", 0, 0),
    ]


def test_a_window_cut_short_gives_no_counts(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.stale_write()
    polls(game, 2)
    game.bugcheck("KeBugCheckEx", 0x1E, 0xC0000005, 0x182BC5, 1, 0x41414140)

    drive(game, tmp_path, request(render=50), placer())

    assert [row["at"] for row in logged(driven_events(tmp_path), "counts")] == ["load", "load"]

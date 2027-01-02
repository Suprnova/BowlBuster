import json
from pathlib import Path
from typing import Any

from contract import schema_errors
from scripted import ScriptedGame
from support import drive, driven_events, polls, route
from test_changes import COUNT, COUNTER, COUNTER_TYPE, PROFILE, TIMER, at_target, dword, request, run, write
from test_result import loaded

from bowlharness.contract.documents import read_document
from bowlharness.contract.generated import result_schema

GLOBALS, LOAD = PROFILE.globals, PROFILE.challenges.saved_state_return
CRASH = ("KeBugCheckEx", 0x1E, 0xC0000005, 0x182BC5, 1, 0x41414140)


def result(directory: Path) -> dict[str, Any]:
    written = json.loads((directory / "out" / "result.json").read_text(encoding="utf-8"))
    assert schema_errors(written, "result") == []
    return written


def statuses(directory: Path) -> list[tuple[str, str]]:
    return [(stretch["at"], stretch["status"]) for stretch in result(directory)["effects"]["changes"]]


def test_a_test_result_names_each_changed_word_and_keeps_its_values_in_memory(tmp_path: Path) -> None:
    injection = {"target": {"lookup": {"id": "0x000000C2", "offset": -0x34}}, "words": [0x38]}
    game = at_target()
    game.drawn()
    write(game, {COUNTER + COUNT: dword(7)})

    run(game, tmp_path, request("inject", tests=[{"step": 1, "injections": [injection]}]))

    written = result(tmp_path)
    render, values = written["effects"]["changes"][0], written["memory"]["changes"][0]
    assert render["objects"] == [{"type": COUNTER_TYPE, "id": 0xC1, "offset": COUNT}]
    assert render["lookup"] == [{"entry": 2, "id": 0xC2, "offset": 4}]
    assert (values["objects"], values["lookup"]) == ([{"old": 0, "new": 7}], [{"old": TIMER, "new": 0}])
    assert written["effects"]["compared"] == list(PROFILE.objects.watched)


def test_a_stretch_without_a_comparison_says_why(tmp_path: Path) -> None:
    no_reset, crashed = at_target(), at_target()
    no_reset.drawn()
    crashed.drawn()
    crashed.reset()
    crashed.bugcheck(*CRASH)

    run(no_reset, tmp_path / "a", request())
    drive(crashed, tmp_path / "b", request(render=50))

    assert statuses(tmp_path / "a") == [
        ("render", "compared"),
        ("reset", "not reached"),
        ("after-reset", "not reached"),
    ]
    assert statuses(tmp_path / "b") == [("render", "compared"), ("reset", "cut"), ("after-reset", "cut")]


def test_a_result_holds_the_task_box_states_and_the_live_challenges(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.reset()
    game.task_box(0xBEEF, 0x40, LOAD)
    game.reset_done()

    run(game, tmp_path, request(render=50))

    effects = result(tmp_path)["effects"]
    assert [(box["id"], box["state"], box["saved"], box["counter"]) for box in effects["task_boxes"]] == [
        (0xBEEF, 0x40, True, 2)
    ]
    assert [row["at"] for row in effects["challenges"] if row["counter"] == 2] == [
        "load",
        "reset",
        "reset_done",
        "scene_exit",
    ]


def test_a_token_gain_is_measured_from_the_test_steps_load_and_logged_as_it_happens(tmp_path: Path) -> None:
    game = at_target()
    game.drawn()
    game.watch(GLOBALS.token_count, 1)
    game.watch(GLOBALS.token_count, 0)
    game.watch(GLOBALS.token_count, 2)
    game.watch(GLOBALS.manliness_count, 30)

    run(game, tmp_path, request(render=50))

    counts = result(tmp_path)["effects"]["counts"]
    assert (counts["start"]["counter"], counts["tokens_gained"], counts["manliness_gained"]) == (2, 2, 30)
    assert [(row["count"], row["old"], row["new"]) for row in counts["writes"]] == [
        ("tokens", 0, 1),
        ("tokens", 1, 0),
        ("tokens", 0, 2),
        ("manliness", 0, 30),
    ]
    gains = [(row["start"], row["tokens"]) for row in driven_events(tmp_path) if row["event"] == "token_gained"]
    assert gains == [(0, 1), (0, 2)]


def test_a_record_measures_from_the_tokens_its_save_gives_and_compares_nothing(tmp_path: Path) -> None:
    game = ScriptedGame()
    game.scene_init("ORIG", 1)
    game.players_done(loaded=False)
    game.watch(GLOBALS.token_count, 50)
    game.loaded()
    game.watch(GLOBALS.token_count, 51)
    polls(game, 14)

    drive(game, tmp_path, route("ORIG"))

    written = result(tmp_path)
    counts = written["effects"]["counts"]
    assert (counts["start"]["tokens"], counts["tokens_gained"]) == (50, 1)
    assert (written["effects"]["compared"], written["effects"]["changes"]) == (None, None)
    assert written["memory"]["changes"] is None


def test_a_version_3_result_without_the_readings_still_reads(tmp_path: Path) -> None:
    drive(loaded(), tmp_path, route("ORIG"))
    written = result(tmp_path)
    written["schema_version"] = 3
    written["effects"] = {"observed": False, "reason": "the observed-fields list is not confirmed"}
    del written["memory"]["changes"]

    read = read_document(result_schema.Result, written, "result")

    assert (read.schema_version, read.effects.counts) == (3, None) and schema_errors(written, "result") == []

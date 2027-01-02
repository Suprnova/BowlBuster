"""Gathers what a run read of the game's state into its result's effects."""

from typing import Any

from bowlharness.contract.documents import read_document
from bowlharness.contract.generated import result_schema as schema
from bowlharness.profiles.profile import PlatformProfile
from bowlharness.recording import stages
from bowlharness.recording.changes import AFTER_RESET
from bowlharness.recording.recorder import Recorder

STRETCHES = (stages.RENDER, stages.RESET, AFTER_RESET)


class EffectLog:
    """Keeps the events that say what changed in the game, for the run's result.

    Gains are measured from the reading at the test step's load, or at the first step's in a record. Each time the
    tokens rise higher above it than before, a ``token_gained`` event is logged.

    Args:
        profile: The platform's addresses and constants.
        recorder: The recorder whose events it follows.
        first_scene: The scene of the route's first step.
        compared: The types of the live objects a test compares; ``None`` in a record.
    """

    def __init__(
        self, profile: PlatformProfile, recorder: Recorder, first_scene: str, compared: tuple[int, ...] | None
    ) -> None:
        self._counts = {profile.globals.token_count: "tokens", profile.globals.manliness_count: "manliness"}
        self._recorder = recorder
        self._first_scene = first_scene
        self._compared = compared
        self._measuring = False
        self._start: schema.CountReading | None = None
        self._gained = {"tokens": 0, "manliness": 0}
        self._task_boxes: list[schema.TaskBoxState] = []
        self._challenges: list[schema.Challenges] = []
        self._readings: list[schema.CountReading] = []
        self._writes: list[schema.CountWrite] = []
        self._changes: dict[str, dict[str, Any]] = {}

    def on_event(self, event: str, fields: dict[str, Any]) -> None:
        """Follows the recorder's events."""
        match event:
            case "scene_init" if self._compared is None and fields["scene"] == self._first_scene:
                self._measuring = True
            case "stage" if fields["stage"] == stages.LOADING and fields["status"] == stages.OPEN:
                self._measuring = True
            case "task_box":
                self._task_boxes.append(self._read(schema.TaskBoxState, fields))
            case "challenges":
                self._challenges.append(self._read(schema.Challenges, fields))
            case "counts":
                reading = self._read(schema.CountReading, fields)
                self._readings.append(reading)
                if self._measuring and self._start is None:
                    self._start = reading
                self._measure("tokens", reading.tokens)
                self._measure("manliness", reading.manliness)
            case "watch" if count := self._counts.get(fields["address"]):
                write = {"count": count, "counter": self._recorder.counter}
                write |= {name: fields[name] for name in ("old", "new", "pc")}
                self._writes.append(self._read(schema.CountWrite, write))
                self._measure(count, fields["new"])
            case "changes":
                self._changes[fields["at"]] = fields

    def effects(self, entered: list[schema.Stage]) -> schema.Effects:
        """What the run read, as its result holds it.

        Args:
            entered: The stages the test step's load entered, which say why a stretch has no comparison.
        """
        return schema.Effects(
            observed=True,
            reason=None,
            task_boxes=self._task_boxes,
            challenges=self._challenges,
            counts=schema.Counts(
                start=self._start,
                tokens_gained=self._gained["tokens"],
                manliness_gained=self._gained["manliness"],
                readings=self._readings,
                writes=self._writes,
            ),
            compared=None if self._compared is None else list(self._compared),
            changes=None if self._compared is None else [self._stretch(at, entered) for at in STRETCHES],
        )

    def values(self) -> list[schema.ChangedValues] | None:
        """The old and new values of the changed words, in the order :meth:`effects` lists them."""
        if self._compared is None:
            return None
        return [
            schema.ChangedValues(
                at=at,
                objects=_values(self._changes.get(at, {}).get("objects")),
                lookup=_values(self._changes.get(at, {}).get("lookup")),
            )
            for at in STRETCHES
        ]

    def _read[T](self, kind: type[T], fields: dict[str, Any]) -> T:
        return read_document(kind, {**fields, "frame": self._recorder.frame()}, "event")

    def _measure(self, count: str, value: int) -> None:
        if self._start is None:
            return
        gain = value - getattr(self._start, count)
        if gain > self._gained[count]:
            self._gained[count] = gain
            if count == "tokens":
                self._recorder.log_event("token_gained", start=self._start.tokens, tokens=value)

    def _stretch(self, at: str, entered: list[schema.Stage]) -> schema.Changes:
        changes = self._changes.get(at)
        if changes is None:
            window = stages.RENDER if at == stages.RENDER else stages.RESET
            status = "cut" if any(stage.stage == window for stage in entered) else "not reached"
        else:
            status = "unreadable" if changes["objects"] is None else "compared"
        objects, lookup = ((changes or {}).get(name) or [] for name in ("objects", "lookup"))
        return schema.Changes(
            at=at,
            status=status,
            objects=[schema.ObjectWord(type=word["type"], id=word["id"], offset=word["offset"]) for word in objects],
            lookup=[schema.LookupWord(entry=word["entry"], id=word["id"], offset=word["offset"]) for word in lookup],
        )


def _values(words: list[dict[str, int]] | None) -> list[schema.ChangedValue]:
    return [schema.ChangedValue(old=word["old"], new=word["new"]) for word in words or []]

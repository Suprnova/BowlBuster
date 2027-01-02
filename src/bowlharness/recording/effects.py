"""Reads what a landing can change in the game's state: task boxes, race timers, tokens and manliness."""

import logging
import struct

from bowlharness.profiles.profile import PlatformProfile
from bowlharness.recording.observe import live_bases, u32
from bowlharness.recording.recorder import Recorder
from bowlharness.recording.stages import COMPLETE, RENDER, RESET
from bowlharness.target import Target, TargetError

log = logging.getLogger(__name__)


class EffectReader:
    """Logs the game's state at set points of every load, as events of the recording.

    A ``challenges`` event holds each task box's id and state and each race timer's id and its best time's raw float,
    when the scene is loaded, before and after each reset, and as the scene is left. A ``counts`` event holds the
    tokens, the manliness and its level, when the scene is loaded and as the test step's render and reset windows
    close. A scene is loaded once its saved state is applied, which follows the players' inits. The harness reports the
    values and doesn't interpret them.

    Args:
        target: The target to read.
        profile: The platform's addresses and constants.
        recorder: The recorder that logs the events.
    """

    def __init__(self, target: Target, profile: PlatformProfile, recorder: Recorder) -> None:
        self._target = target
        self._profile = profile
        self._recorder = recorder

    def on_event(self, event: str, fields: dict[str, object]) -> None:
        """Follows the recorder's events."""
        match event:
            case "loaded":
                self._challenges("load")
                self._counts("load")
            case "reset" | "reset_done" | "scene_exit":
                self._challenges(event)
            case "stage" if fields["stage"] in (RENDER, RESET) and fields["status"] == COMPLETE:
                self._counts(str(fields["stage"]))

    def _challenges(self, at: str) -> None:
        """Logs the scene's task boxes and race timers, or ``None`` in their place when its objects can't be read."""
        read, objects, challenges = self._target.read, self._profile.objects, self._profile.challenges
        counter = self._recorder.counter
        boxes: list[dict[str, int]] = []
        timers: list[dict[str, int]] = []
        try:
            for base in live_bases(read, self._profile):
                kind = read(base + objects.base_type, 1)[0]
                if kind == challenges.task_box:
                    (state,) = struct.unpack("<i", read(base + challenges.task_box_state, 4))
                    boxes.append({"id": u32(read, base + objects.base_id), "state": state})
                elif kind == challenges.race_timer:
                    best = u32(read, base + challenges.race_timer_best)
                    timers.append({"id": u32(read, base + objects.base_id), "best": best})
        except (TargetError, struct.error) as error:
            log.warning("the task boxes and race timers can't be read: %s", error)
            self._recorder.log_event("challenges", at=at, counter=counter, task_boxes=None, race_timers=None)
            return
        self._recorder.log_event("challenges", at=at, counter=counter, task_boxes=boxes, race_timers=timers)

    def _counts(self, at: str) -> None:
        read, globals_ = self._target.read, self._profile.globals
        self._recorder.log_event(
            "counts",
            at=at,
            counter=self._recorder.counter,
            tokens=u32(read, globals_.token_count),
            manliness=u32(read, globals_.manliness_count),
            level=u32(read, globals_.manliness_level),
        )

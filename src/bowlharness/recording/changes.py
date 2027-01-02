"""Compares the scene's live objects and its object lookup table before and after a test's windows and its reset."""

import logging
import struct
from collections.abc import Collection, Iterator
from dataclasses import dataclass

from bowlharness.profiles.profile import PlatformProfile
from bowlharness.recording import stages
from bowlharness.recording.observe import live_bases, u32
from bowlharness.recording.recorder import Recorder
from bowlharness.target import Target, TargetError

log = logging.getLogger(__name__)

AFTER_RESET = "after-reset"


@dataclass(frozen=True)
class _Object:
    """A live object as it was when first seen, since a landing can overwrite its type and its id."""

    address: int
    type: int
    id: int
    size: int


@dataclass(frozen=True)
class _Snapshot:
    objects: list[bytes]
    lookup: bytes


class ChangeReader:
    """Logs which words of the live objects and the lookup table differ across the test step's windows and reset.

    A ``changes`` event is logged for each of three stretches: ``render``, from the first drawn frame, before anything
    is written in it, to the end of the render window; ``reset``, from the first reset's start to its end, with no
    frame of play between; and ``after-reset``, from there to the end of the reset window. Each word is given with its
    object's type and id, its offset, and its old and new value. The objects are those of the first snapshot, whatever
    happens to their headers afterwards.

    It has to hear of an event before whatever writes memory at it.

    Args:
        target: The target to read.
        profile: The platform's addresses and constants.
        recorder: The recorder that logs the events.
        types: The types of the objects to compare.
    """

    def __init__(self, target: Target, profile: PlatformProfile, recorder: Recorder, types: Collection[int]) -> None:
        self._target = target
        self._profile = profile
        self._recorder = recorder
        self._sizes = {kind: size for kind, size in profile.objects.sizes if kind in types}
        self._testing = False
        self._resetting = False
        self._objects: list[_Object] | None = None
        self._table = 0
        self._last: _Snapshot | None = None

    def on_event(self, event: str, fields: dict[str, object]) -> None:
        """Follows the recorder's events."""
        match event:
            case "scene_init":
                self._testing = False
            case "drawn" if self._testing and self._objects is None:
                self._begin()
            case "reset_done" if self._testing and self._resetting:
                self._resetting = False
                self._compare(stages.RESET)
            case "stage":
                self._stage(fields["stage"], fields["status"])

    def _stage(self, stage: object, status: object) -> None:
        match stage, status:
            case stages.LOADING, stages.OPEN:
                self._testing = True
            case stages.RENDER, stages.COMPLETE:
                self._compare(stages.RENDER)
            case stages.RESET, stages.OPEN:
                self._resetting = True
                self._begin()
            case stages.RESET, stages.COMPLETE if not self._resetting:
                self._compare(AFTER_RESET)

    def _begin(self) -> None:
        """Takes the snapshot a stretch starts from."""
        try:
            if self._objects is None:
                self._table = u32(self._target.read, self._profile.objects.lookup)
                self._objects = list(self._find())
            self._last = self._snapshot()
        except (TargetError, struct.error) as error:
            log.warning("the live objects can't be read: %s", error)
            self._last = None

    def _compare(self, at: str) -> None:
        """Logs what changed since the last snapshot, or ``None`` when either of the two couldn't be taken."""
        before = self._last
        self._begin()
        after = self._last
        self._recorder.log_event(
            "changes",
            at=at,
            counter=self._recorder.counter,
            objects=self._object_changes(before, after) if before and after else None,
            lookup=self._lookup_changes(before, after) if before and after else None,
        )

    def _find(self) -> Iterator[_Object]:
        read, layout = self._target.read, self._profile.objects
        for address in live_bases(read, self._profile):
            kind = read(address + layout.base_type, 1)[0]
            if kind in self._sizes:
                yield _Object(address, kind, u32(read, address + layout.base_id), self._sizes[kind])

    def _snapshot(self) -> _Snapshot:
        assert self._objects is not None
        read, layout = self._target.read, self._profile.objects
        return _Snapshot(
            [read(item.address, item.size) for item in self._objects],
            read(self._table, layout.lookup_count * layout.lookup_stride),
        )

    def _object_changes(self, before: _Snapshot, after: _Snapshot) -> list[dict[str, int]]:
        assert self._objects is not None
        return [
            {"type": item.type, "id": item.id, "offset": offset, "old": old, "new": new}
            for item, was, now in zip(self._objects, before.objects, after.objects, strict=True)
            for offset, old, new in _words(was, now)
        ]

    def _lookup_changes(self, before: _Snapshot, after: _Snapshot) -> list[dict[str, int]]:
        """The changed words of the lookup table, each with its entry and the id that entry held before."""
        stride = self._profile.objects.lookup_stride
        return [
            {
                "entry": offset // stride,
                "id": struct.unpack_from("<I", before.lookup, offset - offset % stride)[0],
                "offset": offset % stride,
                "old": old,
                "new": new,
            }
            for offset, old, new in _words(before.lookup, after.lookup)
        ]


def _words(before: bytes, after: bytes) -> Iterator[tuple[int, int, int]]:
    """The dwords that differ: each one's offset, its old value and its new one."""
    if before == after:
        return
    pairs = zip(struct.iter_unpack("<I", before), struct.iter_unpack("<I", after), strict=True)
    for index, ((old,), (new,)) in enumerate(pairs):
        if old != new:
            yield index * 4, old, new

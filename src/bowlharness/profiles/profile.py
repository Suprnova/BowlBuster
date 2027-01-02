"""The platform profile: every address and constant that belongs to one platform's build of the game."""

import hashlib
import json
from dataclasses import asdict, dataclass, fields
from enum import StrEnum


@dataclass(frozen=True)
class Point:
    """A place in the game's code the recorder observes.

    The arguments are the stack words after the return address, which sits at the stack pointer. They are read at the
    entry when the point has one, since a function may overwrite its argument slots before it returns, and otherwise
    at the return.

    Attributes:
        entry: Addresses of the function's first instruction, or of the instruction observed.
        returns: Addresses of every return instruction of the function. The result is in the accumulator there.
        args: How many argument words to read.
    """

    entry: tuple[int, ...] = ()
    returns: tuple[int, ...] = ()
    args: int = 0


@dataclass(frozen=True)
class Points:
    """The points the recorder observes, by event."""

    scene_init: Point
    scene_exit: Point
    alloc: Point
    grow: Point
    push: Point
    pop: Point
    model: Point
    pool_free: Point
    drawn: Point
    frame: Point
    title_entry: Point
    entity: Point
    players_done: Point
    loaded: Point
    scene_id: Point
    first_stale_write: Point
    reset: Point
    reset_done: Point
    task_box: Point
    pad_read: Point


@dataclass(frozen=True)
class Heap:
    """How a heap descriptor is laid out in guest memory.

    A descriptor holds the heap's flags, its depth states and its current depth. A depth state holds a cursor, a block
    count, the bytes used and the bytes wasted. The last block is a pointer to the header of the block last
    allocated, which holds the block's address and size.
    """

    descriptors: int
    stride: int
    flags_offset: int
    states_offset: int
    state_stride: int
    state_count: int
    cursor_offset: int
    blocks_offset: int
    used_offset: int
    wasted_offset: int
    depth_offset: int
    last_block_offset: int
    block_address_offset: int
    block_size_offset: int
    heap0_base: int
    active_heap: int


@dataclass(frozen=True)
class Model:
    """Where the model allocator's fields are read.

    The instance is the result. The flags are an argument. The bypass flag is a global, and the node count a byte of
    the instance.
    """

    bypass: int
    nodes_offset: int
    flags_arg: int


@dataclass(frozen=True)
class Costumes:
    """How the worn player archive of each character is resolved.

    The costume table has an entry per archive: its tag, its character and the cheat-mask bits that enable it. The
    first entries are enabled instead by a row of the extras table, of the given kind, whose id is the entry's index
    plus one. The first enabled entry of a character is the one worn.

    Attributes:
        characters: What a recording calls each character, by the index the table's character field holds.
        tag_prefixes: How the tags of each character's archives start, in the order of ``characters``.
        extra_unlock_offset: Where an extras row holds the chest count that unlocks it.
        chest_count: The dword counting the chests opened, which unlocks an extras row once it reaches the row's count.
    """

    characters: tuple[str, ...]
    tag_prefixes: tuple[str, ...]
    table: int
    count: int
    stride: int
    character_offset: int
    mask_offset: int
    extras_count: int
    extras: int
    extra_stride: int
    extra_state_offset: int
    extra_unlock_offset: int
    extra_kind: int
    extra_entries: int
    cheat_mask: int
    chest_count: int


@dataclass(frozen=True)
class Crash:
    """How a bugcheck is read.

    A bugcheck for an unhandled exception has the given code; its first parameter is the exception's code, and the
    others, by index among the parameters, are the faulting instruction, the kind of access (1 for a write) and the
    address accessed.

    Attributes:
        stack_words: How many stack words a crash record keeps.
        scan_words: How many stack words are searched for return addresses.
        exception_bugcheck: The bugcheck code for an unhandled exception.
        access_violation: The exception code of an access violation.
        instruction_param: The index of the faulting instruction's address among the parameters.
        access_param: The index of the access kind.
        address_param: The index of the address accessed.
    """

    stack_words: int
    scan_words: int
    exception_bugcheck: int
    access_violation: int
    instruction_param: int
    access_param: int
    address_param: int


@dataclass(frozen=True)
class Layers:
    """How the archive layer being loaded is found when a layer's block is allocated.

    The allocation of a layer's block returns to ``site``, as does an archive's asset directory. The layer's block is
    told apart by the function that asked for it: the word ``caller_arg`` of the allocation's stack, which holds that
    function's return address, is ``layer_return`` for a layer. The loader keeps the archive and the layer it is
    loading in two globals. An archive record names its file and holds the array of its layers.

    Attributes:
        site: The return address of the allocation shared by layers and asset directories.
        caller_arg: The argument word of the allocation's stack that holds its caller's return address.
        layer_return: That return address when a layer asked for the block.
        archive: The global that points at the archive record being loaded.
        layer: The global that points at the layer being loaded.
        name_offset: Where an archive record holds its file name, a null-terminated string.
        name_size: The most bytes a file name takes.
        extension: The extension of an archive's file name.
        layers_offset: Where an archive record holds the pointer to its array of layer pointers.
        count_offset: Where an archive record holds the number of layers.
    """

    site: int
    caller_arg: int
    layer_return: int
    archive: int
    layer: int
    name_offset: int
    name_size: int
    extension: str
    layers_offset: int
    count_offset: int


@dataclass(frozen=True)
class Globals:
    """The guest globals the recorder reads.

    Attributes:
        scene_counter: The load counter, already advanced when a scene initialises.
        current_scene: The four characters of the scene being run, valid from its init until its exit.
        frame: A dword that grows by one each frame.
        bowl_statics: First and last dword of the bowl's statics.
        watched: The dwords whose writes are watched.
        watch_stack_words: How many stack words a watch event records.
        sphere: The dword holding the pointer the bowl writes through.
        scene_pointer: The dword holding the pointer to the scene, whose first dword is the scene's id.
    """

    scene_counter: int
    current_scene: int
    frame: int
    bowl_statics: tuple[int, int]
    watched: tuple[int, ...]
    watch_stack_words: int
    sphere: int
    scene_pointer: int
    token_count: int
    manliness_count: int
    manliness_level: int
    play_state: int
    game_mode: int
    active_port: int


@dataclass(frozen=True)
class BowlStorage:
    """What a landing test writes besides the stale pointer (``Globals.sphere``), as leaving an origin would leave it.

    Attributes:
        flag: The byte that, set, makes the player render write through the pointer.
        flag_set: The value the game stores in the flag while a bowl explodes.
        scale: The float the written words scale by.
        scale_threshold: At or below this value the scale is written too.
        scale_value: The value the game's own init gives the scale.
        footprint: The words Bowl Storage writes at its landing, as offsets from ``S`` and the float each holds.
    """

    flag: int
    flag_set: int
    scale: int
    scale_threshold: float
    scale_value: float
    footprint: tuple[tuple[int, float], ...]


@dataclass(frozen=True)
class Objects:
    """How the scene's live objects and the object lookup table are laid out.

    The scene holds an array of pointers to its live bases; a base holds its id and a pointer to its asset, which holds
    its own id. The lookup table is an array of entries, each an id and the object it names.

    Attributes:
        base_count: Where the scene holds the number of live bases.
        base_array: Where the scene holds the pointer to the array of base pointers.
        base_id: Where a base holds its id.
        base_type: Where a base holds its type, a byte.
        base_asset: Where a base holds the pointer to its asset.
        asset_id: Where an asset holds its id.
        lookup: The dword holding the pointer to the lookup table.
        lookup_count: How many entries the table has.
        lookup_stride: The size of an entry, which starts with its id and then holds the object's address.
        sizes: The size of a live base of each type: the type, then the bytes.
        watched: The types whose objects a test compares before and after, unless its request names others.
    """

    base_count: int
    base_array: int
    base_id: int
    base_type: int
    base_asset: int
    asset_id: int
    lookup: int
    lookup_count: int
    lookup_stride: int
    sizes: tuple[tuple[int, int], ...]
    watched: tuple[int, ...]


@dataclass(frozen=True)
class Challenges:
    """What the reads of a level's task boxes and race timers need.

    Attributes:
        box_register: The register that holds the task box where the game sets its state by a call. The state is the
            first argument.
        saved_state_return: The return address of the call that sets a task box's state from the save.
        task_box: The type of a task box's base.
        task_box_state: Where a task box holds its state, a signed dword.
        race_timer: The type of a race timer's base.
        race_timer_best: Where a race timer holds its best time, a float.
    """

    box_register: str
    saved_state_return: int
    task_box: int
    task_box_state: int
    race_timer: int
    race_timer_best: int


@dataclass(frozen=True)
class Buttons:
    """The masks of the buttons in the game's button dword, by name."""

    a: int
    b: int
    x: int
    y: int
    start: int
    back: int
    l: int  # noqa: E741
    r: int
    up: int
    down: int
    left: int
    right: int


@dataclass(frozen=True)
class Control:
    """Where the controller's state holds one button: held while the byte at ``offset``, masked by ``mask``, is above
    ``above``. A press sets every bit of ``mask``.

    Attributes:
        offset: The byte's offset in the state.
        mask: The bits of the byte that belong to the button.
        above: The value the masked byte must exceed: 0 for a digital button, the game's threshold for an analog one.
    """

    offset: int
    mask: int
    above: int = 0


@dataclass(frozen=True)
class Controls:
    """Where the controller's state holds each button, by the names of :class:`Buttons`."""

    a: Control
    b: Control
    x: Control
    y: Control
    start: Control
    back: Control
    l: Control  # noqa: E741
    r: Control
    up: Control
    down: Control
    left: Control
    right: Control


@dataclass(frozen=True)
class Input:
    """How the harness presses buttons at the game's pad read.

    The pad read point is reached once a poll for each open pad, just after the controller's state has been copied
    into the game's buffer for that port and before the game builds its button dword from it, so a button the
    harness sets in the buffer reads to the game as held. The stack holds the port being polled
    (``Globals.active_port`` names the one the controller is on). A pad record holds the held mask, the pressed edge
    and the released edge, and a time per button.

    Attributes:
        port_word: The stack word, counted from the stack pointer, that holds the port being polled.
        active_record: The dword that holds the active pad record's address.
        record_base: Where port 0's pad record starts.
        record_stride: The size of a pad record.
        held_offset: Where a pad record holds the held mask.
        pressed_offset: Where it holds the pressed edge.
        released_offset: Where it holds the released edge.
        times_offset: Where it holds the time of the first button.
        state_base: Where port 0's controller state starts.
        state_size: The size of a port's controller state, which is also the distance between two ports' states.
        controls: Where the controller state holds each button.
        buttons: The button masks of the game's button dword.
        hold_polls: How many polls a press is held for.
        release_polls: How many polls it is released for before the next.
        resend_limit: How many times a press the game didn't take is sent again.
    """

    port_word: int
    active_record: int
    record_base: int
    record_stride: int
    held_offset: int
    pressed_offset: int
    released_offset: int
    times_offset: int
    state_base: int
    state_size: int
    controls: Controls
    buttons: Buttons
    hold_polls: int
    release_polls: int
    resend_limit: int

    def held(self, state: bytes) -> int:
        """The buttons a controller state holds, as the game's button mask."""
        return sum(
            getattr(self.buttons, button.name)
            for button in fields(Buttons)
            if state[(control := getattr(self.controls, button.name)).offset] & control.mask > control.above
        )

    def holding(self, state: bytes, mask: int) -> bytes:
        """``state`` with the buttons of ``mask`` (the game's button mask) held as well."""
        held = bytearray(state)
        for button in fields(Buttons):
            if mask & getattr(self.buttons, button.name):
                control = getattr(self.controls, button.name)
                held[control.offset] |= control.mask
        return bytes(held)


@dataclass(frozen=True)
class GameModes:
    """The values of the game mode (``Globals.game_mode``).

    Attributes:
        boot_movies: The boot logos.
        menu: The title, the main menu and the autosave prompt.
        load_game: Load Game's list of saves.
        pause_menu: The pause menu and the options menu.
        play: A level in play.
        paused: Every mode in which the game is paused.
    """

    boot_movies: int
    menu: int
    load_game: int
    pause_menu: int
    play: int
    paused: tuple[int, ...]


@dataclass(frozen=True)
class FocusRows:
    """The rows of a menu screen, each a small scene base that holds whether the cursor is on it.

    The harness finds a menu's rows by walking the scene's base array for the bases whose dword at ``type_offset`` is
    ``type``; exactly one row of a menu is highlighted, and a Down moves the highlight to the next row.

    Attributes:
        type_offset: Where a row holds its type.
        type: The type of a menu row.
        id: Where a row holds its id, which names the row across scenes.
        flag: Where a row holds its highlight byte, 1 while the cursor is on it.
    """

    type_offset: int
    type: int
    id: int
    flag: int


@dataclass(frozen=True)
class ExtrasScreen:
    """The Extras screen, reached from Options, where an Extras costume is put on or taken off.

    Its controller is the object a menu UI object points to at ``controller``, told apart by its ``vtable``; the
    harness finds that UI object in the scene's base array. The cursor is a row and a column of a grid of ``rows`` by
    ``columns`` bytes, and the ``Extra`` row it is on is ``row * columns + column``.

    Attributes:
        vtable: The controller's vtable.
        controller: Where the UI object holds the controller.
        row: Where the controller holds the cursor's row, which Up and Down move.
        column: Where it holds the cursor's column, which Left and Right move.
        rows: Where it holds the grid's number of rows.
        columns: Where it holds the grid's number of columns.
        options_id: The id of the Extras row of Options, which Options' cursor is moved to by Down.
    """

    vtable: int
    controller: int
    row: int
    column: int
    rows: int
    columns: int
    options_id: int


@dataclass(frozen=True)
class MenuScreens:
    """The menu's screens: objects a fixed distance apart, which the active-menu pointer points into.

    The pointer holds whichever screen is active, and for a while after Options closes that is still Options, so the
    pause menu's screen is found by its name.

    Attributes:
        stride: The distance between two screens.
        name: Where a screen holds the hash of its name.
        pause_menu: The pause menu's name hash.
        accepted: Where the pause menu's screen holds the dword that changes each time the task selection and warp
            confirmation take an A.
        reach: How many screens either side of the active one the pause menu's may be.
    """

    stride: int
    name: int
    pause_menu: int
    accepted: int
    reach: int


@dataclass(frozen=True)
class Cheats:
    """How the cheat entry and its table are read.

    The cheat entry takes the pressed X and Y buttons into a history, counted and timed out by its own dwords. A row of
    the cheat table names the history it matches, the callback it calls, the bit it sets in the cheat mask, and flags,
    one of which makes it toggle the bit. A request names a cheat that gives no costume, and the profile maps each name
    to its bit, so the code entered is the table's row with that bit.

    Attributes:
        held: The held mask the entry needs and no more: both triggers.
        count: The dword holding the number of presses in the history.
        timeout: The dword holding the float that counts down to clearing the history.
        history: The first of the history's dwords.
        history_length: How many dwords the history has.
        table: The first row of the cheat table.
        rows: How many rows the table has.
        row_stride: The size of a row.
        sequence_offset: Where a row holds the address of its sequence.
        mask_offset: Where it holds its mask bit.
        flags_offset: Where it holds its flags.
        toggle_flag: The flag that makes the row toggle its bit.
        clear_polls: How many polls a half-entered history takes to clear: its timeout, with room to spare.
        names: The cheats a request can name, each with its bit in the cheat mask.
    """

    held: int
    count: int
    timeout: int
    history: int
    history_length: int
    table: int
    rows: int
    row_stride: int
    sequence_offset: int
    mask_offset: int
    flags_offset: int
    toggle_flag: int
    clear_polls: int
    names: tuple[tuple[str, int], ...]

    def bit(self, name: str) -> int | None:
        """The cheat-mask bit of the cheat called ``name``, or ``None`` when no cheat is."""
        return dict(self.names).get(name)


@dataclass(frozen=True)
class Navigation:
    """What the harness reads and waits for while it moves through the game.

    Attributes:
        modes: The game mode values.
        playing: The play state (``Globals.play_state``) of a level in play.
        control_off: The dword holding the mask of what owns the player's control; zero when the player has it.
        talk_box: The bit of that mask that a conversation holds.
        render_gate: The byte that is non-zero once the player is drawn.
        movie_flag: The dword that is ``movie_playing`` while a Bink movie plays.
        movie_playing: The movie flag's value while a movie plays.
        menu_world: The dword holding the pause menu's world, zero-based.
        menu_slot: The dword holding its task slot, zero-based.
        menu_start_world: The world the pause menu opens on when the game opens it.
        menu_scenes: The pause menu's table of scenes, a row per world, filled when the game boots.
        menu_row_stride: The size of a row.
        menu_slot_stride: The size of a slot in a row, which starts with the scene's four characters.
        cheats: The cheat entry.
        title_start: The dword that changes when the title takes Start.
        menu_active: The dword holding a pointer to the active menu: zero when the pause menu opens, and non-zero once
            it accepts input.
        ready_seconds: The most time, in seconds, a menu may take to become active or to change. Menu transitions
            run on real time, so their length in polls depends on how fast the run is; the wait is for the game's
            signal, and this only ends a run whose signal never comes.
        menu_screens: The dword that counts the menu screens opened and closed: it rises by 1 when Options opens and
            by 2 when it closes.
        action_polls: How many polls a press has to show its effect before it is sent again, and how far apart the
            presses go that nothing confirms.
        chosen_save: The dword holding the save slot Load Game's A chose, from 0; -1 while the list is open.
        focus: The rows of the main menu and of Options, through which a Down is confirmed.
        extras: The Extras screen.
        confirm_presses: How many times A is pressed to select a task and confirm its warp.
        screens: The menu's screens, through which each A of the warp's confirmation is confirmed. Each A is sent
            once the last has been taken, since each step of the confirmation ignores input for a while after it
            begins.
        warp_wait_polls: How many polls a warp normally takes to begin after its last A is counted; after that long
            without a load, A is pressed again.
        warp_polls: How many polls the confirmed warp has to begin loading.
    """

    modes: GameModes
    playing: int
    control_off: int
    talk_box: int
    render_gate: int
    movie_flag: int
    movie_playing: int
    menu_world: int
    menu_slot: int
    menu_start_world: int
    menu_scenes: int
    menu_row_stride: int
    menu_slot_stride: int
    cheats: Cheats
    title_start: int
    menu_active: int
    ready_seconds: float
    menu_screens: int
    action_polls: int
    chosen_save: int
    focus: FocusRows
    extras: ExtrasScreen
    confirm_presses: int
    screens: MenuScreens
    warp_wait_polls: int
    warp_polls: int


class Ready(StrEnum):
    """The signal that says a scene's player is ready for the next step."""

    FIRST_FRAME = "first_frame"
    CONTROL = "control"
    DRAWN_AND_CONTROL = "drawn_and_control"


@dataclass(frozen=True)
class SceneClass:
    """A class of scenes that become ready the same way.

    Attributes:
        name: What a recording calls the class.
        scenes: The scenes in it.
        ready: The signal that ends the wait.
        settle_frames: How many frames the signal must hold.
    """

    name: str
    scenes: tuple[str, ...]
    ready: Ready
    settle_frames: int


@dataclass(frozen=True)
class SceneClasses:
    """The scene classes, and the class of every scene in none of them.

    Attributes:
        classes: The classes with scenes.
        other: The class of every other scene.
        stall_frames: How many frames without the draw (``undrawn``) or without control (``control_off``) end a wait.
    """

    classes: tuple[SceneClass, ...]
    other: SceneClass
    stall_frames: int

    def of(self, scene: str) -> SceneClass:
        """The class of ``scene``."""
        return next((found for found in self.classes if scene in found.scenes), self.other)


@dataclass(frozen=True)
class PlatformProfile:
    """Everything the harness knows about one platform's build of the game.

    Attributes:
        name: The platform, as a recording names it.
        arch: The processor architecture.
        registers: The registers a capture and a crash record read, by name.
        code: First and one past the last address of the game's code.
        static_range: First and one past the last address of the data and zero-initialised sections.
        heap_block_size: The size of the block the game takes for its heaps.
        frame_rate: The game's frames per second, which turns a window given in seconds into guest frames.
        boot_scene: The scene the game boots into.
        boot_counter: The load counter at the boot scene.
        boot_return: The return address of the call that initialises the boot scene.
        kernel_base: Where the kernel image is mapped.
        bugcheck_ordinals: The kernel export ordinals of ``KeBugCheck`` and ``KeBugCheckEx``.
    """

    name: str
    arch: str
    registers: tuple[str, ...]
    code: tuple[int, int]
    static_range: tuple[int, int]
    heap_block_size: int
    frame_rate: int
    boot_scene: str
    boot_counter: int
    boot_return: int
    kernel_base: int
    bugcheck_ordinals: tuple[int, int]
    points: Points
    heap: Heap
    model: Model
    costumes: Costumes
    layers: Layers
    crash: Crash
    globals: Globals
    bowl_storage: BowlStorage
    objects: Objects
    challenges: Challenges
    input: Input
    navigation: Navigation
    scene_classes: SceneClasses

    @property
    def digest(self) -> str:
        """A hash of the whole profile, for a run's manifest."""
        canonical = json.dumps(asdict(self), sort_keys=True, separators=(",", ":"))
        return hashlib.sha256(canonical.encode()).hexdigest()

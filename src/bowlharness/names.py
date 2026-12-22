"""The rule for names that files and folders are named after."""

import re

_NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]*")


def check_file_name(field: str, name: str) -> None:
    """Refuses a name that could lead out of its folder. Raises ``ValueError`` naming the field at fault."""
    if not _NAME.fullmatch(name):
        raise ValueError(
            f"{field} must be letters, digits, '.', '_' and '-', starting with a letter or digit, got {name!r}"
        )

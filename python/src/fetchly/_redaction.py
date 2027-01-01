"""Masks values whose name looks sensitive. The rules are the same in every language, see spec/."""

from __future__ import annotations

import re
from urllib.parse import unquote, urlsplit, urlunsplit

MASK = "[REDACTED]"

_SENSITIVE_NAME = re.compile(
    r"auth|cookie|token|secret|password|passwd|pwd|key|signature|credential|session|jwt|^(sig|code|sid)\Z",
    re.IGNORECASE,
)
# Bodies have fields such as "author" and "code" that a report needs, so fewer names count there.
_SENSITIVE_FIELD = re.compile(
    r"token|secret|password|passwd|pwd|credential|api[_-]?key|private[_-]?key|authorization|cookie"
    r"|^(jwt|pw|session[_-]?id|cvv|cvc)\Z",
    re.IGNORECASE,
)
_QUERY_PAIR = re.compile(r"(?<=[?&])([^=&]*)=[^&]*")
_UNRESERVED_ESCAPE = re.compile(r"%([0-9a-f]{2})", re.IGNORECASE)
# The end of a value can be missing, because a long body is cut before it is masked.
# A list or an object is masked as a whole.
_JSON_PROPERTY = re.compile(
    r'"([^"\\]*)"(\s*:\s*)(?:"(?:[^"\\]|\\.)*+(?:"|\\?\Z)|-?[0-9][0-9.eE+-]*|([\[{]))', re.DOTALL
)
_FORM_PAIR = re.compile(r'(?:^|(?<=&))([^=&\s{}<>"]+)=[^&\s]*')


def is_sensitive(name: str) -> bool:
    """Whether the value of a header or a query parameter with this name is masked."""
    return _SENSITIVE_NAME.search(name) is not None


def is_sensitive_field(name: str) -> bool:
    """Whether the value of a JSON property or a form field with this name is masked."""
    return _SENSITIVE_FIELD.search(name) is not None


def mask_address(address: str) -> str:
    """Masks query values, and leaves out user information and the fragment, which can carry credentials."""
    try:
        parts = urlsplit(address)
    except ValueError:
        return "(invalid URL)"
    address = urlunsplit((parts.scheme, parts.netloc.rpartition("@")[2], parts.path, parts.query, ""))
    address = _UNRESERVED_ESCAPE.sub(_normalize_unreserved, address)
    return _QUERY_PAIR.sub(
        lambda pair: f"{pair[1]}={MASK}" if is_sensitive(unquote(pair[1])) else pair[0], address
    )


def _normalize_unreserved(match: re.Match[str]) -> str:
    character = chr(int(match[1], 16))
    return character if character.isascii() and (character.isalnum() or character in "-._~") else match[0]


def mask_header(name: str, value: str) -> str:
    """Masks the value of a header by the name of the header."""
    if is_sensitive(name):
        return MASK
    return mask_address(value) if name.lower() in ("location", "referer") else value


def mask_body(body: str) -> str:
    """Masks JSON properties and form fields by name."""
    body = _mask_json(body)
    return _FORM_PAIR.sub(
        lambda match: f"{match[1]}={MASK}" if is_sensitive_field(unquote(match[1])) else match[0], body
    )


def _mask_json(body: str) -> str:
    parts: list[str] = []
    position = 0
    for match in _JSON_PROPERTY.finditer(body):
        if match.start() < position or not is_sensitive_field(match[1]):
            continue
        parts += [body[position : match.end(2)], f'"{MASK}"']
        position = _end_of_nested(body, match.start(3)) if match[3] else match.end()
    return "".join([*parts, body[position:]])


_TEXT_OR_BRACKET = re.compile(r'"(?:[^"\\]|\\.)*+(?:"|\\?\Z)|[\[\]{}]', re.DOTALL)


def _end_of_nested(body: str, start: int) -> int:
    """Finds the bracket that closes the one at the start, or the end of the body when it was cut."""
    depth = 0
    for match in _TEXT_OR_BRACKET.finditer(body, start):
        if match[0] in ("[", "{"):
            depth += 1
        elif match[0] in ("]", "}"):
            depth -= 1
            if depth == 0:
                return match.end()
    return len(body)

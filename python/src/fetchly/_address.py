"""Builds the address of a request. The rules are the same in every language, see spec/."""

from __future__ import annotations

import re
from collections.abc import Iterable, Mapping
from typing import TypeAlias
from urllib.parse import quote, urlsplit, urlunsplit

Value: TypeAlias = str | int | float | bool | None
Values: TypeAlias = Mapping[str, Value | Iterable[Value]]

_HTTP = re.compile(r"https?://", re.IGNORECASE)
# "items:search" is a path, but "localhost:5000" and "ftp://host" are addresses of their own.
_OTHER_ADDRESS = re.compile(r"[A-Za-z][A-Za-z0-9+.-]*:(//|[0-9])")
_LONE_PERCENT = re.compile(r"%(?![0-9A-Fa-f]{2})")


def to_text(value: Value) -> str:
    """Writes a value as other languages and JSON do: true, not True."""
    if value is None:
        return ""
    return str(value).lower() if isinstance(value, bool) else str(value)


def to_pairs(values: Values | None) -> list[tuple[str, str]]:
    """Lists every name with its value. A name with several values is there once for each."""
    pairs: list[tuple[str, str]] = []
    for name, value in (values or {}).items():
        if value is None or isinstance(value, str) or not isinstance(value, Iterable):
            pairs.append((name, to_text(value)))
        else:
            pairs.extend((name, to_text(item)) for item in value)
    return pairs


def build_address(
    base: str | None, route: str, path: Mapping[str, str | int] | None, query: Values | None
) -> str:
    """Joins the parts to one absolute address."""
    route = _fill_in(route, path or {})
    if _HTTP.match(route):
        address = route
    elif not base:
        raise ValueError(
            "The address must start with http:// or https://, because the client has no base URL."
        )
    elif not _HTTP.match(base):
        raise ValueError("The base URL must start with http:// or https://.")
    elif _OTHER_ADDRESS.match(route.lstrip("/")):
        raise ValueError("The route looks like an address of its own. Start it with http:// or https://.")
    elif route:
        parts = urlsplit(base)
        address = f"{parts.scheme}://{parts.netloc}{parts.path.rstrip('/')}/{route.lstrip('/')}"
    else:
        address = base

    pairs = "&".join(f"{quote(name, safe='')}={quote(value, safe='')}" for name, value in to_pairs(query))
    return clean_address(address, pairs)


def clean_address(address: str, more_query: str = "") -> str:
    """Escapes what cannot be sent as it is, and takes out "." and "..", as a browser does."""
    host = _normalize_host(address)
    scheme, _, folder, query, fragment = urlsplit(_escape(address))
    if more_query:
        query += ("&" if query and not query.endswith("&") else "") + more_query
    return urlunsplit((scheme, host, _resolve(folder), query, fragment))


def _fill_in(route: str, path: Mapping[str, str | int]) -> str:
    for name, value in path.items():
        placeholder = "{" + name + "}"
        if placeholder not in route:
            raise ValueError(f"The route does not contain the path parameter '{placeholder}'.")
        text = to_text(value)
        # An address treats these as navigation, also when escaped, and would silently change the target.
        if text in ("", ".", ".."):
            raise ValueError(f"The path parameter '{name}' cannot be None, empty, '.' or '..'.")
        # Escaped values cannot contain braces, so a value is never mistaken for a later placeholder.
        route = route.replace(placeholder, quote(text, safe=""))
    return route


def _escape(address: str) -> str:
    return quote(_LONE_PERCENT.sub("%25", address), safe="!#$%&'()*+,/:;=?@[]~")


def _normalize_host(address: str) -> str:
    parts = urlsplit(address)
    if not parts.hostname:
        raise ValueError("The address has no host.")
    user, at, host = parts.netloc.rpartition("@")
    default_port = ":443" if parts.scheme == "https" else ":80"
    host = host.lower().removesuffix(default_port)
    return _escape(user) + at + (host if host.isascii() else host.encode("idna").decode())


def _resolve(path: str) -> str:
    result: list[str] = []
    segments = path.split("/")[1:]
    for index, segment in enumerate(segments):
        plain = segment.replace("%2e", ".").replace("%2E", ".")
        if plain == ".." and result:
            result.pop()
        if plain not in (".", ".."):
            result.append(segment)
        elif index == len(segments) - 1:
            result.append("")
    return "/" + "/".join(result)

"""A request with what came back, as text for a log or a bug report."""

from __future__ import annotations

import re
from collections.abc import Callable, Iterable, Iterator
from contextlib import contextmanager
from contextvars import ContextVar
from datetime import UTC, datetime, timedelta
from email.message import Message

from ._redaction import MASK, is_sensitive_field, mask_address, mask_body, mask_header

MAX_BODY_LENGTH = 4096
Pairs = Iterable[tuple[str, str]]
_TEXT_TYPE = re.compile(r"^text/|json|xml|javascript|x-www-form-urlencoded|graphql|yaml", re.IGNORECASE)


class Exchange:
    """One request and its response, or the reason why there is none.

    Sensitive values are masked when it is created, so it never holds them. They are found by name: headers,
    query values, JSON properties and form fields. URL paths and other text are not masked.
    """

    method: str
    address: str
    """The address that was requested, before any redirect."""
    status: int | None
    """The status, or None when no response arrived."""
    outcome: str
    """What happened, for example ``500 Internal Server Error``."""
    elapsed: float
    """Seconds until the whole response was there, or until the request failed."""

    def __init__(
        self,
        method: str,
        address: str,
        headers: Pairs,
        body: bytes | None,
        parts: Iterable[str],
        *,
        sent_at: datetime,
        elapsed: float,
        status: int | None = None,
        reason: str = "",
        response_headers: Pairs = (),
        response_body: bytes = b"",
        error: BaseException | None = None,
    ) -> None:
        self.method = method
        self.address = mask_address(address)
        self.status = status
        self.elapsed = elapsed
        self.outcome = (
            f"{status} {reason}".rstrip()
            if error is None
            else f"no response ({type(error).__name__}: {error})"
        )
        self._sent_at = sent_at
        self._parts = list(parts)
        self._headers, self._body, self._is_cut = _describe(headers, body)
        self._response_headers, self._response_body, _ = _describe(response_headers, response_body)

    def to_curl(self) -> str:
        """Writes a curl command that sends the same request. Replace the masked values before you run it."""
        command = "curl"
        # curl chooses GET by itself, and POST for a body.
        if self.method != ("POST" if self._body is not None or self._parts else "GET"):
            command += " --head" if self.method == "HEAD" else f" -X {self.method}"
        lines = [f"{command} {_quote(self.address)}"]
        for name, value in self._headers:
            # curl writes these itself, and a boundary of its own for a form.
            if name.lower() != "content-length" and not (self._parts and name.lower() == "content-type"):
                lines.append(f"-H {_quote(f'{name}: {value}')}")
        lines += [f"-F {_quote(part)}" for part in self._parts]
        if self._body is not None:
            lines.append(f"--data-raw {_quote(self._body)}")
        cut = "\n# The body is longer than this and was cut." if self._is_cut else ""
        return " \\\n  ".join(lines) + cut

    def to_bug_report(self, expected: str | None = None) -> str:
        """Writes a bug report in Markdown that can be pasted into a work item without editing.

        ``expected`` is what should have happened, such as ``201 Created``. By default, a successful status.
        """
        outcome = " ".join(self.outcome.splitlines())
        return "\n\n".join(
            [
                f"# {self.method} {self.address}: {outcome}",
                "## Steps to reproduce",
                "Send this request:",
                _block("shell", self.to_curl()),
                "## Expected result",
                expected or "A successful status (2xx).",
                "## Actual result",
                outcome,
                _block("text", str(self)),
                f"- **Sent:** {self._sent_at:%Y-%m-%d %H:%M:%S} UTC",
            ]
        )

    def __str__(self) -> str:
        """Writes the request and the response. Each body is limited to 4096 characters."""
        sent = [f"> {self.method} {self.address}", *(f"> {name}: {value}" for name, value in self._headers)]
        if self._body:
            sent += ["", self._body]
        sent += [f"> {part}" for part in self._parts]
        received = [f"< {self.outcome}, after {self.elapsed * 1000:.0f} ms"]
        received += [f"< {name}: {value}" for name, value in self._response_headers]
        if self._response_body:
            received += ["", self._response_body]
        return "\n".join([*sent, "", *received])

    def __repr__(self) -> str:
        return f"<{self.method} {self.address}: {self.outcome}>"


_recorder: ContextVar[Callable[[Exchange], object] | None] = ContextVar("fetchly_recorder", default=None)


@contextmanager
def record(on_exchange: Callable[[Exchange], object] | None = None) -> Iterator[list[Exchange]]:
    """Lists every request that this test sends inside the block, also one without a response.

    Tests that run at the same time don't see each other's requests. ``on_exchange`` is called for each too.
    A recording inside another one takes its place until it ends. A new thread is only recorded when it is
    started with ``asyncio.to_thread`` or a copy of the current context.
    """
    exchanges: list[Exchange] = []

    def add(exchange: Exchange) -> None:
        exchanges.append(exchange)
        if on_exchange is not None:
            on_exchange(exchange)

    token = _recorder.set(add)
    try:
        yield exchanges
    finally:
        _recorder.reset(token)


def recorder() -> Callable[[Exchange], object] | None:
    """The recording of this test, if there is one."""
    return _recorder.get()


def started(elapsed: float) -> datetime:
    """The time at which something started that took this long until now."""
    return datetime.now(UTC) - timedelta(seconds=elapsed)


def describe_field(name: str, value: str) -> str:
    """Writes a field of an upload as curl does."""
    return f"{name}={MASK if is_sensitive_field(name) else value}"


def media_type(headers: Pairs) -> tuple[str | None, str | None]:
    """Reads the type and the charset from the headers."""
    message = Message()
    for name, value in headers:
        if name.lower() == "content-type":
            message["Content-Type"] = value
            return message.get_content_type(), message.get_content_charset()
    return None, None


def decode(body: bytes, charset: str | None) -> str:
    """Reads a body as text. UTF-8 when the server names no charset, or one that does not exist."""
    try:
        return body.decode(charset if charset not in (None, "utf-8") else "utf-8-sig", "replace")
    except LookupError:
        return body.decode("utf-8-sig", "replace")


def _describe(headers: Pairs, body: bytes | None) -> tuple[list[tuple[str, str]], str | None, bool]:
    headers = list(headers)
    masked = [(name, mask_header(name, value)) for name, value in headers]
    if not body:
        return masked, None, False
    kind, charset = media_type(headers)
    if kind is not None and not _TEXT_TYPE.search(kind):
        return masked, f"({len(body)} bytes of {kind})", False
    text = decode(body, charset)
    if len(text) <= MAX_BODY_LENGTH:
        return masked, mask_body(text), False
    return masked, f"{mask_body(text[:MAX_BODY_LENGTH])}... ({len(text)} characters in total)", True


def _quote(value: str) -> str:
    return "'" + value.replace("'", "'\\''") + "'"


def _block(language: str, content: str) -> str:
    # A fence has to be longer than any row of backticks in its content.
    fence = "```"
    while fence in content:
        fence += "`"
    return f"{fence}{language}\n{content}\n{fence}"

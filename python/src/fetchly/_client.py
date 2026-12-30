"""The clients, and the response that they return."""

from __future__ import annotations

import asyncio
import base64
import dataclasses
import enum
import http
import http.client
import json
import re
import secrets
import ssl
import time
import uuid
from collections.abc import Iterable, Iterator, Mapping
from datetime import date, timedelta
from functools import cached_property, partial
from typing import Any, TypedDict, Unpack
from urllib.parse import quote_plus

from ._address import Values, build_address, to_pairs
from ._exchange import Exchange, Pairs, decode, describe_field, media_type, recorder, started
from ._redaction import mask_address
from ._transport import NetworkTransport, Reply, Request, Transport

_METHOD_OR_HEADER = re.compile(r"[!#$%&'*+.^_`|~0-9A-Za-z-]+")
_MAX_TIMEOUT = 2_147_483  # Longer ones do not fit in the timers of every system.
_BAD_HEADER_VALUE = re.compile(r"[\x00\r\n]|[^\x00-\xff]")


class RequestError(Exception):
    """No response arrived. The cause is the error of the network."""


class RequestTimeoutError(RequestError, TimeoutError):
    """No complete response arrived in time."""


class StatusError(Exception):
    """The status was not 2xx. The message has a bug report, in which sensitive values are masked by name."""

    def __init__(self, message: str, response: Response) -> None:
        super().__init__(message)
        self.response = response


@dataclasses.dataclass(frozen=True, slots=True)
class File:
    """A file to upload."""

    name: str
    """The file name that the server sees."""
    content: bytes = dataclasses.field(repr=False)
    type: str = "application/octet-stream"


class Options(TypedDict, total=False):
    """What a request can have. All of it is optional."""

    path: Mapping[str, str | int]
    """The values of ``{names}`` in the route. They are escaped."""
    query: Values
    """Query parameters. They are escaped. A list repeats the name, and None sends an empty value."""
    headers: Mapping[str, str]
    json: Any
    """A value to send as JSON. None is no body."""
    body: str | bytes | None
    """A finished body. A text is sent as JSON, unless a Content-Type header says otherwise."""
    form: Values | None
    """Fields of a form."""
    files: Mapping[str, File | Iterable[File]] | None
    """Files to upload, by the name of their field. ``form`` can be sent along."""
    timeout: float | timedelta | None
    """Seconds for the whole request, with redirects and the body. None is no limit."""


class Headers(Mapping[str, str]):
    """Headers of a response, in any case. Repeated ones are joined with a comma."""

    def __init__(self, pairs: Pairs) -> None:
        self._values: dict[str, tuple[str, list[str]]] = {}
        for name, value in pairs:
            self._values.setdefault(name.lower(), (name, []))[1].append(value)

    def __getitem__(self, name: str) -> str:
        return ", ".join(self._values[name.lower()][1])

    def __iter__(self) -> Iterator[str]:
        return (name for name, _ in self._values.values())

    def __len__(self) -> int:
        return len(self._values)

    def get_all(self, name: str) -> list[str]:
        """Returns each value of a header that can be there more than once, such as Set-Cookie."""
        return list(self._values.get(name.lower(), ("", []))[1])

    def __repr__(self) -> str:
        return f"<Headers: {', '.join(self)}>"


class Response:
    """What came back. A 404 or 500 is an ordinary response, because a test may want to check it."""

    def __init__(self, request: Request, reply: Reply, elapsed: float, parts: list[str]) -> None:
        self.status = reply.status
        self.reason = _find_reason(reply)
        """The text beside the status, such as ``Not Found``."""
        self.headers = Headers(reply.headers)
        self.body = reply.body
        self.url = reply.url or request.url
        """The address of the response, after redirects."""
        self.elapsed = elapsed
        """Seconds until the whole response was there."""
        self.sent_body = (
            request.body.decode("utf-8", "replace") if request.body is not None and not parts else None
        )
        """The body of the request. None for an upload."""
        self._make_exchange = partial(
            Exchange, request.method, request.url, request.headers, None if parts else request.body, parts,
            sent_at=started(elapsed), elapsed=elapsed,
            status=reply.status, reason=self.reason, response_headers=reply.headers, response_body=reply.body,
        )  # fmt: skip

    @property
    def ok(self) -> bool:
        """Whether the status is 2xx."""
        return 200 <= self.status < 300

    @cached_property
    def text(self) -> str:
        """The body as text."""
        return decode(self.body, media_type(self.headers.items())[1])

    def json(self) -> Any:
        """Reads the body as JSON, whatever the status is. Raises a ValueError when it isn't JSON."""
        return json.loads(self.text)

    def data(self) -> Any:
        """Reads the body as JSON when it holds the result, and returns None otherwise.

        That is with a 2xx or 409 status, and not for a page, plain text or a PDF. So a test can check the
        status first, without an error from an answer that isn't JSON.
        """
        kind = media_type(self.headers.items())[0]
        has_data = (self.ok or self.status == 409) and kind not in (
            "text/html",
            "text/plain",
            "application/pdf",
        )
        return self.json() if has_data and self.text.strip() else None

    @cached_property
    def exchange(self) -> Exchange:
        """The request and this response as text, with sensitive values masked by name."""
        return self._make_exchange()

    def to_bug_report(self, expected: str | None = None) -> str:
        """Writes a bug report in Markdown that can be pasted into a work item without editing.

        ``expected`` is what should have happened, such as ``201 Created``. By default, a successful status.
        """
        return self.exchange.to_bug_report(expected)

    def to_curl(self) -> str:
        """Writes a curl command that sends the same request. Replace the masked values before you run it."""
        return self.exchange.to_curl()

    def ensure_success(self) -> Response:
        """Raises a StatusError with a bug report when the status isn't 2xx. Use it for setup calls."""
        if self.ok:
            return self
        exchange = self.exchange
        summary = f"{exchange.method} {exchange.address} returned {exchange.outcome}"
        raise StatusError(f"{summary} in {self.elapsed * 1000:.0f} ms\n\n{self.to_bug_report()}", self)

    def __repr__(self) -> str:
        return f"<Response {self.exchange!r}>"


class Client:
    """Sends requests to one service. Safe to use from several threads.

    ``base_url`` keeps its path: ``https://shop.test/api`` and ``/orders`` become ``https://shop.test/api/orders``.
    ``headers`` go with every request. ``timeout`` is in seconds, for a whole request. Give a ``transport``
    to answer requests without a network in a unit test.
    """

    def __init__(
        self,
        base_url: str | None = None,
        *,
        headers: Mapping[str, str] | None = None,
        timeout: float | timedelta | None = 100,
        follow_redirects: bool = True,
        ssl_context: ssl.SSLContext | None = None,
        transport: Transport | None = None,
    ) -> None:
        self._base_url = base_url
        self._headers = dict(headers or {})
        self._timeout = _to_seconds(timeout)
        self._transport = transport or NetworkTransport(
            follow_redirects=follow_redirects, ssl_context=ssl_context
        )

    def request(self, method: str, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a request and returns the response, also when its status is an error.

        Raises a RequestError when no response arrives.
        """
        request, parts = _build(self._base_url, self._headers, method, route, options)
        timeout = _to_seconds(options["timeout"]) if "timeout" in options else self._timeout
        begin = time.perf_counter()
        try:
            reply = self._transport(request, timeout)
        except (OSError, http.client.HTTPException) as error:
            elapsed = time.perf_counter() - begin
            failure = _to_request_error(request, error, timeout)
            if on_exchange := recorder():
                on_exchange(
                    Exchange(
                        request.method,
                        request.url,
                        request.headers,
                        None if parts else request.body,
                        parts,
                        sent_at=started(elapsed),
                        elapsed=elapsed,
                        error=error,
                    )  # fmt: skip
                )
            raise failure from error
        response = Response(request, reply, time.perf_counter() - begin, parts)
        if on_exchange := recorder():
            on_exchange(response.exchange)
        return response

    def get(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a GET request."""
        return self.request("GET", route, **options)

    def post(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a POST request."""
        return self.request("POST", route, **options)

    def put(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a PUT request."""
        return self.request("PUT", route, **options)

    def patch(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a PATCH request."""
        return self.request("PATCH", route, **options)

    def delete(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a DELETE request."""
        return self.request("DELETE", route, **options)

    def head(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a HEAD request."""
        return self.request("HEAD", route, **options)


class AsyncClient:
    """The same as Client, with ``await``. Each request runs in a thread, so it doesn't hold up other work.

    Cancelling the ``await`` doesn't stop a request that was sent already. It ends at its timeout.
    """

    def __init__(
        self,
        base_url: str | None = None,
        *,
        headers: Mapping[str, str] | None = None,
        timeout: float | timedelta | None = 100,
        follow_redirects: bool = True,
        ssl_context: ssl.SSLContext | None = None,
        transport: Transport | None = None,
    ) -> None:
        self._client = Client(
            base_url,
            headers=headers,
            timeout=timeout,
            follow_redirects=follow_redirects,
            ssl_context=ssl_context,
            transport=transport,
        )

    async def request(self, method: str, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a request and returns the response, also when its status is an error.

        Raises a RequestError when no response arrives.
        """
        return await asyncio.to_thread(partial(self._client.request, method, route, **options))

    async def get(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a GET request."""
        return await self.request("GET", route, **options)

    async def post(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a POST request."""
        return await self.request("POST", route, **options)

    async def put(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a PUT request."""
        return await self.request("PUT", route, **options)

    async def patch(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a PATCH request."""
        return await self.request("PATCH", route, **options)

    async def delete(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a DELETE request."""
        return await self.request("DELETE", route, **options)

    async def head(self, route: str = "", **options: Unpack[Options]) -> Response:
        """Sends a HEAD request."""
        return await self.request("HEAD", route, **options)


def basic_auth(user: str, password: str) -> str:
    """Writes the value of an Authorization header for a user name and a password."""
    if ":" in user:
        raise ValueError("A user name cannot contain a colon.")
    return "Basic " + base64.b64encode(f"{user}:{password}".encode()).decode()


def _build(
    base_url: str | None, defaults: Mapping[str, str], method: str, route: str, options: Options
) -> tuple[Request, list[str]]:
    unknown = options.keys() - Options.__annotations__.keys()
    if unknown:
        raise TypeError(f"A request has no option named {', '.join(sorted(unknown))}.")
    if not _METHOD_OR_HEADER.fullmatch(method):
        raise ValueError("The method is not a valid HTTP method.")
    url = build_address(base_url, route, options.get("path"), options.get("query"))

    # A header of the request takes the place of the same one of the client.
    headers = {name.lower(): (name, value) for name, value in defaults.items()}
    headers.update({name.lower(): (name, value) for name, value in (options.get("headers") or {}).items()})
    for name, value in headers.values():
        # The value stays out of the message, because it can be a secret.
        if not _METHOD_OR_HEADER.fullmatch(name):
            raise ValueError("A header has a name that is not valid.")
        if not isinstance(value, str) or _BAD_HEADER_VALUE.search(value):
            raise ValueError(f"The header '{name}' has a value that cannot be sent.")

    body, content_type, parts = _build_body(options)
    own_type = headers.pop("content-type", None)
    if parts and own_type is not None:
        raise ValueError("Content-Type cannot be set for an upload, because it has to contain the boundary.")
    pairs = list(headers.values())
    if own_type is not None:
        pairs.append(own_type)
    elif content_type is not None:
        pairs.append(("Content-Type", content_type))
    return Request(method.upper(), url, tuple(pairs), body), parts


def _build_body(options: Options) -> tuple[bytes | None, str | None, list[str]]:
    given = [name for name in ("json", "body", "form", "files") if options.get(name) is not None]
    if len(given) > 1 and given != ["form", "files"]:
        raise ValueError(f"A request has one body, and not {' and '.join(given)} together.")
    form = to_pairs(options.get("form"))
    if (files := options.get("files")) is not None:
        listed = [
            (field, file)
            for field, value in files.items()
            for file in ([value] if isinstance(value, File) else value)
        ]
        boundary = "fetchly-" + secrets.token_hex(16)
        parts = [describe_field(name, value) for name, value in form]
        parts += [f"{field}=@{file.name};type={file.type}" for field, file in listed]
        if parts:
            return _build_upload(form, listed, boundary), f"multipart/form-data; boundary={boundary}", parts
        return None, None, []
    if options.get("form") is not None:
        encoded = "&".join(
            f"{quote_plus(name, safe='')}={quote_plus(value, safe='')}" for name, value in form
        )
        return encoded.encode(), "application/x-www-form-urlencoded", []
    body = options.get("body")
    if isinstance(body, bytes):
        return body, "application/octet-stream", []
    if (value := options.get("json")) is not None:
        body = json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":"), default=_to_json)
    return (None, None, []) if body is None else (body.encode(), "application/json; charset=utf-8", [])


def _build_upload(form: list[tuple[str, str]], files: list[tuple[str, File]], boundary: str) -> bytes:
    # Quoting follows the WHATWG form-data rules that browsers use.
    def quote(value: str) -> str:
        return '"' + value.replace("\r", "%0D").replace("\n", "%0A").replace('"', "%22") + '"'

    content = bytearray()
    for name, value in form:
        content += (
            f"--{boundary}\r\nContent-Disposition: form-data; name={quote(name)}\r\n\r\n{value}\r\n".encode()
        )
    for name, file in files:
        if _BAD_HEADER_VALUE.search(file.type):
            raise ValueError(f"The type of the file in '{name}' is not valid.")
        content += (
            f"--{boundary}\r\nContent-Disposition: form-data; name={quote(name)}; "
            f"filename={quote(file.name)}\r\n"
            f"Content-Type: {file.type}\r\n\r\n"
        ).encode()
        content += file.content + b"\r\n"
    return bytes(content + f"--{boundary}--\r\n".encode())


def _to_json(value: object) -> object:
    if dataclasses.is_dataclass(value) and not isinstance(value, type):
        return {item.name: getattr(value, item.name) for item in dataclasses.fields(value)}
    if isinstance(value, date):
        return value.isoformat()
    if isinstance(value, enum.Enum):
        return value.value
    if isinstance(value, uuid.UUID):
        return str(value)
    raise TypeError(f"A value of type {type(value).__name__} cannot be written as JSON.")


def _to_seconds(timeout: float | timedelta | None) -> float | None:
    seconds = timeout.total_seconds() if isinstance(timeout, timedelta) else timeout
    if seconds is not None and not 0 < seconds <= _MAX_TIMEOUT:
        raise ValueError("A timeout must be positive. None is no limit.")
    return seconds


def _find_reason(reply: Reply) -> str:
    if reply.reason is not None:
        return reply.reason
    try:
        return http.HTTPStatus(reply.status).phrase
    except ValueError:
        return ""


def _to_request_error(request: Request, error: Exception, timeout: float | None) -> RequestError:
    call = f"{request.method} {mask_address(request.url)}"
    if isinstance(error, TimeoutError):
        limit = "" if timeout is None else f" within {timeout:g} seconds"
        return RequestTimeoutError(f"{call} got no response{limit}.")
    return RequestError(f"{call} got no response ({type(error).__name__}: {error}).")

"""Sends one request over the network with the standard library."""

from __future__ import annotations

import base64
import http.client
import socket
import ssl
import threading
import time
import urllib.request
from collections.abc import Callable
from dataclasses import dataclass, field, replace
from typing import TypeAlias
from urllib.parse import unquote, urljoin, urlsplit, urlunsplit

from ._address import clean_address
from ._redaction import is_sensitive

_MAX_REDIRECTS = 50


@dataclass(frozen=True, slots=True)
class Request:
    """What is sent: the finished address, the headers and the body."""

    method: str
    url: str = field(repr=False)
    headers: tuple[tuple[str, str], ...] = field(default=(), repr=False)
    body: bytes | None = field(default=None, repr=False)


@dataclass(frozen=True, slots=True)
class Reply:
    """What came back. A stub in a unit test returns one of these."""

    status: int
    body: bytes = field(default=b"", repr=False)
    headers: tuple[tuple[str, str], ...] = field(default=(), repr=False)
    reason: str | None = None
    """The text beside the status. By default, the usual one."""
    url: str | None = field(default=None, repr=False)
    """The address after redirects. By default, the one of the request."""


Transport: TypeAlias = Callable[[Request, float | None], Reply]
"""Sends a request within the given number of seconds."""


class NetworkTransport:
    """Sends requests over HTTP/1.1, with a new connection for each and without cookies."""

    def __init__(self, *, follow_redirects: bool = True, ssl_context: ssl.SSLContext | None = None) -> None:
        self._follow_redirects = follow_redirects
        self._ssl_context = ssl_context

    def __call__(self, request: Request, timeout: float | None) -> Reply:
        deadline = None if timeout is None else time.monotonic() + timeout
        for _ in range(_MAX_REDIRECTS):
            reply = self._send(request, deadline)
            following = _follow(request, reply) if self._follow_redirects else None
            if following is None:
                return reply
            request = following
        return reply

    def _send(self, request: Request, deadline: float | None) -> Reply:
        parts = urlsplit(request.url)
        timeout = _remaining(deadline)
        target = urlunsplit(("", "", parts.path or "/", parts.query, ""))
        host, port = parts.hostname or "", parts.port
        headers = dict(request.headers)
        proxy = _find_proxy(parts.scheme, parts.netloc.rpartition("@")[2])
        connection: http.client.HTTPConnection
        if parts.scheme == "https":
            context = self._ssl_context or _default_context()
            if proxy is None:
                connection = http.client.HTTPSConnection(host, port, timeout=timeout, context=context)
            else:
                connection = http.client.HTTPSConnection(*proxy.address, timeout=timeout, context=context)
                connection.set_tunnel(host, port, proxy.headers)
        elif proxy is None:
            connection = http.client.HTTPConnection(host, port, timeout=timeout)
        else:
            connection = http.client.HTTPConnection(*proxy.address, timeout=timeout)
            target = urlunsplit(
                (parts.scheme, parts.netloc.rpartition("@")[2], parts.path or "/", parts.query, "")
            )
            headers.update(proxy.headers)

        try:
            connection.connect()
            with _Limit(connection.sock, _remaining(deadline)):
                connection.request(request.method, target, request.body, headers)
                response = connection.getresponse()
                return Reply(
                    response.status,
                    response.read(),
                    tuple(response.getheaders()),
                    response.reason,
                    request.url,
                )
        finally:
            connection.close()


class _Limit:
    """Ends a connection when time runs out. The timeout of a socket starts again with each piece."""

    def __init__(self, connection: socket.socket, timeout: float | None) -> None:
        self._connection = connection
        self._is_over = False
        self._timer = None if timeout is None else threading.Timer(timeout, self._stop)

    def __enter__(self) -> None:
        if self._timer is not None:
            self._timer.daemon = True
            self._timer.start()

    def __exit__(self, *_: object) -> None:
        if self._timer is not None:
            self._timer.cancel()
        if self._is_over:
            raise TimeoutError("timed out")

    def _stop(self) -> None:
        self._is_over = True
        try:
            # Past the TLS layer, which another thread is reading from.
            socket.socket.shutdown(self._connection, socket.SHUT_RDWR)
        except OSError:
            pass  # It was closed already.


@dataclass(frozen=True, slots=True)
class _Proxy:
    address: tuple[str, int]
    headers: dict[str, str] = field(repr=False)


def _find_proxy(scheme: str, host: str) -> _Proxy | None:
    """Reads the proxy from the system, such as from HTTPS_PROXY and NO_PROXY."""
    address = urllib.request.getproxies().get(scheme)
    if not address or urllib.request.proxy_bypass(host):
        return None
    parts = urlsplit(address if "://" in address else f"http://{address}")
    if parts.scheme != "http" or not parts.hostname:
        raise OSError(
            f"The {scheme} proxy of this system is not an http:// address, which is the only supported kind"
        )
    headers = {}
    if parts.username is not None:
        login = f"{unquote(parts.username)}:{unquote(parts.password or '')}".encode()
        headers["Proxy-Authorization"] = "Basic " + base64.b64encode(login).decode()
    return _Proxy((parts.hostname, parts.port or 80), headers)


_shared_context: ssl.SSLContext | None = None


def _default_context() -> ssl.SSLContext:
    global _shared_context
    if _shared_context is None:  # Loading the certificates takes a while.
        _shared_context = ssl.create_default_context()
    return _shared_context


def _remaining(deadline: float | None) -> float | None:
    if deadline is None:
        return None
    remaining = deadline - time.monotonic()
    if remaining <= 0:
        raise TimeoutError("timed out")
    return remaining


def _follow(request: Request, reply: Reply) -> Request | None:
    location = next((value for name, value in reply.headers if name.lower() == "location"), None)
    if reply.status not in (300, 301, 302, 303, 307, 308) or not location:
        return None
    # A server can send a space or a letter such as é, which a request cannot.
    address = urljoin(request.url, location.encode("latin-1", "replace").decode("utf-8", "replace"))
    before, after = urlsplit(request.url), urlsplit(address)
    if after.scheme not in ("http", "https") or (before.scheme == "https" and after.scheme == "http"):
        return None  # As in .NET: never from a safe connection to one that others can read.
    is_same_site = (before.scheme, before.hostname, before.port) == (after.scheme, after.hostname, after.port)
    becomes_get = (request.method == "POST" and reply.status in (300, 301, 302)) or (
        request.method != "HEAD" and reply.status == 303
    )
    headers = tuple(
        (name, value)
        for name, value in request.headers
        if name.lower() != "authorization"
        and (is_same_site or not is_sensitive(name))
        and not (becomes_get and name.lower().startswith("content-"))
    )
    request = replace(request, url=clean_address(address), headers=headers)
    return replace(request, method="GET", body=None) if becomes_get else request

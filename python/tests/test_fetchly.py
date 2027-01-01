"""What the shared cases can't hold: the network, errors, recording and what Python has of its own."""

from __future__ import annotations

import asyncio
import base64
import contextlib
import enum
import socket
import ssl
import threading
import time
import uuid
from collections.abc import Callable, Iterator
from dataclasses import dataclass
from datetime import date, timedelta
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any

import pytest
import trustme

import fetchly


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    seen: list[Any]

    def answer(self) -> None:
        body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        self.seen.append((self.command, self.path, dict(self.headers.items()), body))
        action, _, rest = self.path.partition("?")[0].strip("/").partition("/")
        if action == "redirect":
            status, _, target = rest.partition("/")
            self.reply(int(status), b"", ("Location", target.replace("%7C", "/")))
        elif action == "loop":
            self.reply(302, b"", ("Location", "/loop"))
        elif action == "drip":
            self.send_response(200)
            self.send_header("Content-Length", "1000")
            self.end_headers()
            try:
                for _ in range(100):
                    self.wfile.write(b"x")
                    self.wfile.flush()
                    time.sleep(0.05)
            except OSError:
                pass
        elif action == "short":
            self.reply(200, b"abc", ("Content-Length", "10"))
            self.close_connection = True
        elif action == "cookies":
            self.reply(200, b"", ("Set-Cookie", "a=1"), ("Set-Cookie", "b=2"))
        else:
            self.reply(200, body)

    do_GET = do_POST = do_PUT = do_PATCH = do_DELETE = do_HEAD = do_PURGE = answer

    def reply(self, status: int, body: bytes, *headers: tuple[str, str]) -> None:
        self.send_response(status)
        for name, value in headers:
            self.send_header(name, value)
        if "Content-Length" not in dict(headers):
            self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def log_message(self, *_: object) -> None:
        pass


@dataclass
class Server:
    url: str
    seen: list[Any]


class FixtureServer(ThreadingHTTPServer):
    tls: ssl.SSLContext | None = None

    def get_request(self) -> tuple[socket.socket, Any]:
        connection, address = super().get_request()
        if self.tls is None:
            return connection, address
        try:
            return self.tls.wrap_socket(connection, server_side=True), address
        except BaseException:
            connection.close()
            raise


@pytest.fixture
def server(monkeypatch: pytest.MonkeyPatch) -> Iterator[Server]:
    monkeypatch.setenv("NO_PROXY", "*")
    monkeypatch.setenv("no_proxy", "*")
    yield from run_server()


def run_server(tls: ssl.SSLContext | None = None) -> Iterator[Server]:
    seen: list[Any] = []
    server = FixtureServer(("127.0.0.1", 0), type("Own", (Handler,), {"seen": seen}))
    server.tls = tls
    server.daemon_threads = True
    server.block_on_close = False
    threading.Thread(target=server.serve_forever, args=(0.01,), daemon=True).start()
    yield Server(f"{'https' if tls else 'http'}://127.0.0.1:{server.server_port}", seen)
    server.shutdown()
    server.server_close()


@pytest.fixture(scope="module")
def authority() -> trustme.CA:
    return trustme.CA()


@pytest.fixture
def trusting(authority: trustme.CA) -> ssl.SSLContext:
    context = ssl.create_default_context()
    authority.configure_trust(context)
    return context


@pytest.fixture
def safe_server(authority: trustme.CA, monkeypatch: pytest.MonkeyPatch) -> Iterator[Server]:
    monkeypatch.setenv("NO_PROXY", "*")
    monkeypatch.setenv("no_proxy", "*")
    context = ssl.create_default_context(ssl.Purpose.CLIENT_AUTH)
    authority.issue_cert("127.0.0.1").configure_cert(context)
    yield from run_server(context)


def stub(status: int = 200, body: bytes = b"", *headers: tuple[str, str]) -> Callable[..., fetchly.Client]:
    return lambda **options: fetchly.Client(
        "https://shop.test", transport=lambda *_: fetchly.Reply(status, body, headers), **options
    )


@pytest.mark.parametrize("method", ["get", "post", "put", "patch", "delete", "head"])
def test_every_method_reaches_the_server(server: Server, method: str) -> None:
    response = getattr(fetchly, method)(f"{server.url}/x", headers={"X-Trace": "7"})
    assert (response.status, response.ok, response.reason) == (200, True, "OK")
    assert response.url == f"{server.url}/x"
    assert response.elapsed > 0
    assert server.seen[0][:2] == (method.upper(), "/x")
    assert server.seen[0][2]["X-Trace"] == "7"
    assert fetchly.request("purge", server.url).ok
    assert server.seen[1][0] == "PURGE"


def test_a_body_arrives(server: Server) -> None:
    response = fetchly.post(server.url, json={"name": "é", "big": "x" * 200_000})
    assert response.json() == {"name": "é", "big": "x" * 200_000}


def test_an_upload_arrives(server: Server) -> None:
    files = {"photo": [fetchly.File('a"b.png', b"\x00\r\n", "image/png"), fetchly.File("é.txt", b"2")]}
    response = fetchly.post(server.url, form={"title": "é"}, files=files)
    boundary = server.seen[0][2]["Content-Type"].partition("boundary=")[2]
    assert response.sent_body is None
    assert response.body == (
        f"--{boundary}\r\nContent-Disposition: form-data; name=\"title\"\r\n\r\né\r\n"
        f'--{boundary}\r\nContent-Disposition: form-data; name="photo"; filename="a%22b.png"\r\n'
        f"Content-Type: image/png\r\n\r\n\x00\r\n\r\n"
        f'--{boundary}\r\nContent-Disposition: form-data; name="photo"; filename="é.txt"\r\n'
        f"Content-Type: application/octet-stream\r\n\r\n2\r\n--{boundary}--\r\n"
    ).encode()  # fmt: skip


@pytest.mark.parametrize(
    ("status", "method", "following"),
    [
        (302, "POST", "GET"),
        (303, "PUT", "GET"),
        (302, "PUT", "PUT"),
        (307, "POST", "POST"),
        (301, "HEAD", "HEAD"),
    ],
)
def test_redirects_keep_or_change_the_method(
    server: Server, status: int, method: str, following: str
) -> None:
    response = fetchly.request(
        method,
        f"{server.url}/redirect/{status}/|end",
        body="{}",
        headers={"Authorization": "x", "Cookie": "a=1"},
    )
    assert (response.status, response.url) == (200, f"{server.url}/end")
    sent_method, path, headers, body = server.seen[1]
    assert (sent_method, path) == (following, "/end")
    assert body == (b"" if following == "GET" else b"{}")
    assert ("Content-Type" in headers) == (following != "GET")
    assert "Authorization" not in headers
    assert headers["Cookie"] == "a=1"


def test_secret_headers_stay_away_from_another_site(server: Server) -> None:
    other = server.url.replace("127.0.0.1", "localhost").replace("/", "|")
    headers = {"X-Api-Key": "hidden", "Cookie": "hidden", "X-Trace": "7"}
    assert fetchly.get(f"{server.url}/redirect/302/{other}|end", headers=headers).ok
    assert "hidden" not in str(server.seen[1])
    assert server.seen[1][2]["X-Trace"] == "7"


def test_redirects_can_be_off_and_have_an_end(server: Server) -> None:
    client = fetchly.Client(server.url, follow_redirects=False)
    assert client.get("redirect/302/|end").headers["location"] == "/end"
    assert fetchly.get(f"{server.url}/loop").status == 302
    assert len(server.seen) == 51
    # Somewhere else than HTTP is not followed, and stays a response that a test can check.
    assert fetchly.get(f"{server.url}/redirect/302/file:||etc").status == 302


def test_a_timeout_counts_for_the_whole_request(server: Server) -> None:
    begin = time.perf_counter()
    with fetchly.record() as exchanges, pytest.raises(fetchly.RequestTimeoutError) as caught:
        fetchly.get(f"{server.url}/drip?token=hidden", timeout=timedelta(seconds=0.3))
    assert time.perf_counter() - begin < 2
    assert str(caught.value) == f"GET {server.url}/drip?token=[REDACTED] got no response within 0.3 seconds."
    assert isinstance(caught.value, TimeoutError)
    assert exchanges[0].outcome == "no response (TimeoutError: timed out)"


def test_a_server_that_never_answers(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("NO_PROXY", "*")
    monkeypatch.setenv("no_proxy", "*")
    with socket.create_server(("127.0.0.1", 0)) as listener:
        with pytest.raises(fetchly.RequestTimeoutError):
            fetchly.get(f"http://127.0.0.1:{listener.getsockname()[1]}", timeout=0.1)


def test_a_failed_connection_is_an_error_with_a_report(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("NO_PROXY", "*")
    monkeypatch.setenv("no_proxy", "*")
    with socket.create_server(("127.0.0.1", 0)) as listener:
        port = listener.getsockname()[1]
    with (
        fetchly.record() as exchanges,
        pytest.raises(fetchly.RequestError, match="GET http://127.0.0.1") as caught,
    ):
        fetchly.get(f"http://127.0.0.1:{port}")
    assert isinstance(caught.value.__cause__, ConnectionRefusedError)
    assert exchanges[0].status is None
    assert "## Actual result\n\nno response (ConnectionRefusedError: " in exchanges[0].to_bug_report()


def test_half_a_response_is_an_error(server: Server) -> None:
    with pytest.raises(fetchly.RequestError, match="IncompleteRead"):
        fetchly.get(f"{server.url}/short")


def test_a_proxy_gets_the_request_and_its_own_login(server: Server, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("NO_PROXY", raising=False)
    monkeypatch.delenv("no_proxy", raising=False)
    monkeypatch.setenv("http_proxy", server.url.replace("//", "//me:p%40ss@"))
    assert fetchly.get("http://user:hidden@shop.test/x?a=1").ok
    _, path, headers, _ = server.seen[0]
    assert (path, headers["Host"]) == ("http://shop.test/x?a=1", "shop.test")
    assert headers["Proxy-Authorization"] == "Basic " + base64.b64encode(b"me:p@ss").decode()
    monkeypatch.setenv("http_proxy", "socks5://127.0.0.1:1")
    with pytest.raises(fetchly.RequestError, match="only supported kind"):
        fetchly.get("http://shop.test/")


def test_https_checks_the_certificate(safe_server: Server, trusting: ssl.SSLContext) -> None:
    client = fetchly.Client(safe_server.url, ssl_context=trusting)
    assert client.post("x", body="a").text == "a"
    with pytest.raises(fetchly.RequestTimeoutError):
        client.get("drip", timeout=0.3)
    with pytest.raises(fetchly.RequestError, match="CERTIFICATE_VERIFY_FAILED"):
        fetchly.get(safe_server.url)


def test_https_server_accepts_a_trusted_request_after_a_failed_handshake(
    safe_server: Server, trusting: ssl.SSLContext
) -> None:
    with pytest.raises(fetchly.RequestError, match="CERTIFICATE_VERIFY_FAILED"):
        fetchly.get(safe_server.url)
    assert fetchly.Client(safe_server.url, ssl_context=trusting).get("x").ok
    assert len(safe_server.seen) == 1


def test_a_redirect_never_leaves_https(safe_server: Server, trusting: ssl.SSLContext) -> None:
    target = safe_server.url.replace("https", "http").replace("/", "%7C")
    assert fetchly.Client(ssl_context=trusting).get(f"{safe_server.url}/redirect/302/{target}").status == 302
    assert len(safe_server.seen) == 1


def test_https_goes_through_a_tunnel_of_the_proxy(
    safe_server: Server, trusting: ssl.SSLContext, monkeypatch: pytest.MonkeyPatch
) -> None:
    asked: list[bytes] = []

    def pipe(source: socket.socket, target: socket.socket) -> None:
        with contextlib.suppress(OSError):
            while data := source.recv(65536):
                target.sendall(data)

    def tunnel(listener: socket.socket) -> None:
        inside, _ = listener.accept()
        head = b""
        while b"\r\n\r\n" not in head:
            head += inside.recv(1024)
        asked.append(head)
        outside = socket.create_connection(("127.0.0.1", int(safe_server.url.rpartition(":")[2])))
        inside.sendall(b"HTTP/1.1 200 OK\r\n\r\n")
        threading.Thread(target=pipe, args=(outside, inside), daemon=True).start()
        pipe(inside, outside)

    with socket.create_server(("127.0.0.1", 0)) as listener:
        threading.Thread(target=tunnel, args=(listener,), daemon=True).start()
        monkeypatch.delenv("NO_PROXY", raising=False)
        monkeypatch.delenv("no_proxy", raising=False)
        monkeypatch.setenv("https_proxy", f"127.0.0.1:{listener.getsockname()[1]}")
        assert fetchly.Client(ssl_context=trusting).post(safe_server.url, body="a").text == "a"
    assert asked[0].startswith(b"CONNECT 127.0.0.1:")


def test_repeated_headers_are_all_there(server: Server) -> None:
    headers = fetchly.get(f"{server.url}/cookies").headers
    assert headers["set-cookie"] == "a=1, b=2"
    assert headers.get_all("SET-COOKIE") == ["a=1", "b=2"]
    assert headers.get_all("x") == [] and headers.get("x") is None
    assert "a=1" not in repr(headers)


class Color(enum.Enum):
    RED = "red"


@dataclass
class Order:
    item: str
    due: date
    color: Color
    id: uuid.UUID


def test_python_values_become_json() -> None:
    order = Order("chair", date(2026, 12, 30), Color.RED, uuid.UUID(int=1))
    response = stub()().post("x", json=[order])
    assert response.sent_body == (
        '[{"item":"chair","due":"2026-12-30","color":"red","id":"00000000-0000-0000-0000-000000000001"}]'
    )
    with pytest.raises(TypeError, match="type object cannot"):
        stub()().post("x", json=object())
    with pytest.raises(ValueError):
        stub()().post("x", json=float("nan"))


def test_python_values_in_an_address() -> None:
    response = stub()().get("{id}", path={"id": 7}, query={"on": True, "size": [1, 2.5], "none": None})
    assert response.url == "https://shop.test/7?on=true&size=1&size=2.5&none="


def test_a_header_of_the_request_wins() -> None:
    client = stub()(headers={"X-Trace": "client", "Accept": "a"})
    text = str(client.get(headers={"x-trace": "request"}).exchange)
    assert "> x-trace: request\n" in text and "> Accept: a\n" in text and "client" not in text


@pytest.mark.parametrize("value", ["hidden\r\nX: 1", "hidden€"])
def test_a_bad_header_never_shows_its_value(value: str) -> None:
    with pytest.raises(ValueError, match="'X-Key'") as caught:
        stub()().get(headers={"X-Key": value})
    assert "hidden" not in str(caught.value)


def test_mistakes_are_errors() -> None:
    client = stub()()
    with pytest.raises(TypeError, match="jsn"):
        client.get(jsn={})  # type: ignore[call-arg]
    with pytest.raises(ValueError, match="json and form"):
        client.post(json={}, form={"a": "1"})
    with pytest.raises(ValueError, match="timeout"):
        client.get(timeout=0)
    with pytest.raises(ValueError, match="method"):
        client.request("GET /x")
    with pytest.raises(ValueError, match="name"):
        client.get(headers={"a b": "1"})
    with pytest.raises(ValueError, match="type of the file"):
        client.post(files={"a": fetchly.File("a", b"", "a\r\nb")})
    with pytest.raises(ValueError, match="http://"):
        fetchly.get("orders")
    with pytest.raises(ValueError, match="address of its own"):
        client.get("localhost:5000/orders")
    with pytest.raises(ValueError, match="no host"):
        fetchly.get("https:///x")


def test_text_follows_the_charset() -> None:
    assert (
        stub(200, "é".encode("latin-1"), ("content-type", "text/plain; charset=ISO-8859-1"))().get().text
        == "é"
    )
    assert stub(200, "\ufeffé".encode())().get().text == "é"
    assert stub(200, "é".encode(), ("Content-Type", "text/plain; charset=unknown"))().get().text == "é"


def test_ensure_success_raises_the_report() -> None:
    passed = stub(204)().get()
    assert passed.ensure_success() is passed
    with pytest.raises(fetchly.StatusError) as caught:
        stub(409, b"taken")().get("users").ensure_success()
    message = str(caught.value)
    assert message.startswith("GET https://shop.test/users returned 409 Conflict in ")
    assert "\n\n# GET https://shop.test/users: 409 Conflict\n" in message and "\ntaken\n" in message
    assert caught.value.response.status == 409


def test_nothing_shows_a_secret_by_accident() -> None:
    sent: list[object] = []

    def transport(request: fetchly.Request, _: float | None) -> fetchly.Reply:
        reply = fetchly.Reply(299, b'{"token":"hidden"}', (("Set-Cookie", "hidden"),))
        sent.extend([request, reply])
        return reply

    client = fetchly.Client(
        "https://me:hidden@shop.test", headers={"Authorization": "hidden"}, transport=transport
    )
    response = client.post("a?key=hidden", json={"password": "hidden"}, timeout=None)
    everything = [response, response.exchange, response.headers, str(response.exchange), client, *sent]
    assert "hidden" not in repr(everything)
    assert repr(response) == "<Response <POST https://shop.test/a?key=[REDACTED]: 299>>"


def test_a_long_body_is_cut_and_a_secret_at_the_cut_stays_out() -> None:
    body = '{"a":"' + "x" * 4070 + '","token":"hidden-secret"}'
    response = stub(200, body.encode())().post(body=body)
    assert "hid" not in response.to_bug_report()
    assert response.to_curl().endswith("\n# The body is longer than this and was cut.")
    assert f"... ({len(body)} characters in total)" in str(response.exchange)


def test_masking_is_fast() -> None:
    begin = time.perf_counter()
    for body in ('"' * 4096, '"a":"' + "\\" * 4090, "a=" * 2048, "&" * 4096, "a" * 4096):
        stub(200, body.encode())().get().to_bug_report()
    assert time.perf_counter() - begin < 2


def test_a_recording_has_every_request_of_its_own_test() -> None:
    client = stub()()
    outer: list[str] = []
    client.get("before")
    with fetchly.record(lambda exchange: outer.append(exchange.address)) as first:
        client.get("one")
        with fetchly.record() as second:
            client.get("two")
        client.get("three")
    client.get("after")
    assert outer == [exchange.address for exchange in first]
    assert outer == ["https://shop.test/one", "https://shop.test/three"]
    assert [exchange.address for exchange in second] == ["https://shop.test/two"]


def test_the_async_client_works_at_the_same_time_and_is_recorded(server: Server) -> None:
    async def run() -> list[fetchly.Response]:
        client = fetchly.AsyncClient(server.url)
        calls = [getattr(client, name)(name) for name in ("get", "post", "put", "patch", "delete", "head")]
        return await asyncio.gather(*calls, client.request("PURGE"))

    with fetchly.record() as exchanges:
        responses = asyncio.run(run())
    assert [response.exchange.method for response in responses] == [
        "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "PURGE",
    ]  # fmt: skip
    assert len(exchanges) == 7


def test_basic_auth() -> None:
    assert fetchly.basic_auth("me", "pä:ss") == "Basic " + base64.b64encode("me:pä:ss".encode()).decode()
    with pytest.raises(ValueError):
        fetchly.basic_auth("a:b", "c")

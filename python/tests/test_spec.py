"""Runs the cases in the spec folder, which the Fetchly of every language must pass."""

import json
import re
from pathlib import Path
from typing import Any

import pytest

import fetchly

SPEC = Path(__file__).parents[2] / "spec"


def cases(name: str) -> Any:
    items = json.loads((SPEC / f"{name}.json").read_text("utf-8"))
    return [pytest.param(item, id=item.get("name", str(index))) for index, item in enumerate(items)]


@pytest.mark.parametrize("case", cases("addresses"))
def test_address(case: dict[str, Any]) -> None:
    query: dict[str, list[str | None]] = {}
    for name, value in case.get("query", []):
        query.setdefault(name, []).append(value)
    sent: list[str] = []

    def transport(request: fetchly.Request, _: float | None) -> fetchly.Reply:
        sent.append(request.url)
        return fetchly.Reply(200)

    client = fetchly.Client(case.get("base"), transport=transport)
    if case.get("error"):
        with pytest.raises(ValueError):
            client.get(case["route"], path=case.get("path", {}), query=query)
        assert not sent
    else:
        client.get(case["route"], path=case.get("path", {}), query=query)
        assert sent == [case["address"]]


@pytest.mark.parametrize("case", cases("bodies"))
def test_body(case: dict[str, Any]) -> None:
    sent: list[fetchly.Request] = []

    def transport(request: fetchly.Request, _: float | None) -> fetchly.Reply:
        sent.append(request)
        return fetchly.Reply(200)

    options: fetchly.Options = {name: case[name] for name in ("headers", "body", "form") if name in case}  # type: ignore[assignment]
    if case.get("file"):
        options["files"] = {"file": fetchly.File("a.txt", b"a")}
    client = fetchly.Client("https://shop.test", transport=transport)
    if case.get("error"):
        with pytest.raises(ValueError):
            client.post("x", **options)
        assert not sent
    else:
        assert client.post("x", **options).sent_body == case.get("sent")
        types = [value for name, value in sent[0].headers if name.lower() == "content-type"]
        assert types == ([case["contentType"]] if "contentType" in case else [])


@pytest.mark.parametrize("case", cases("data"))
def test_data(case: dict[str, Any]) -> None:
    reply = fetchly.Reply(case["status"], case["body"].encode(), (("Content-Type", case["type"]),))
    response = fetchly.Client(transport=lambda *_: reply).get("https://shop.test")
    assert response.data() == ([1] if case["hasData"] else None)


@pytest.mark.parametrize("case", cases("reports"))
def test_report(case: dict[str, Any]) -> None:
    asked, answered = case["request"], case.get("response", {"status": 200})
    headers = list(answered.get("headers", {}).items())
    if "type" in answered:
        headers.append(("Content-Type", answered["type"]))
        headers.append(("Content-Length", str(len(answered["body"].encode()))))
    reply = fetchly.Reply(answered["status"], answered.get("body", "").encode(), tuple(headers))
    options: fetchly.Options = {name: asked[name] for name in ("headers", "body", "form") if name in asked}  # type: ignore[assignment]
    if file := asked.get("file"):
        options["files"] = {file["field"]: fetchly.File(file["name"], b"x", file["type"])}
    response = fetchly.Client(transport=lambda *_: reply).request(
        asked["method"], asked["address"], **options
    )

    if "curl" in case:
        assert response.to_curl() == case["curl"]
    if "report" in case:
        report = re.sub(r"after \d+ ms", "after {time} ms", response.to_bug_report(case.get("expected")))
        report = re.sub(r"\d{4}-\d\d-\d\d \d\d:\d\d:\d\d UTC", "{date} UTC", report)
        assert report.split("\n") == case["report"]

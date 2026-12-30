# Fetchly for Python

HTTP for API tests. A failed call becomes a bug report that you can paste into Jira, Azure Boards or a GitHub issue as it is.

> **Not released yet.** The package will be `o0lp-fetchly` on PyPI. Until then, install it from a copy of this repository with `pip install ./python`.

```python
import fetchly

api = fetchly.Client("https://practice-automation.o0lp.com/api")


def test_todo_is_created():
    response = api.post("todos", json={"title": "Buy milk"})

    assert response.status == 201, response.to_bug_report("201 Created")
    assert response.json()["status"] == "todo"
```

It runs as it is, against our [practice site](https://practice-automation.o0lp.com), which is made for trying out tests. Send an empty title, and the message has everything that a developer needs. This one is shortened:

````markdown
# POST https://practice-automation.o0lp.com/api/todos: 422 Unprocessable Entity

## Steps to reproduce

Send this request:

```shell
curl 'https://practice-automation.o0lp.com/api/todos' \
  -H 'Content-Type: application/json; charset=utf-8' \
  --data-raw '{"title":""}'
```

## Expected result

201 Created

## Actual result

422 Unprocessable Entity

```text
> POST https://practice-automation.o0lp.com/api/todos
> Content-Type: application/json; charset=utf-8

{"title":""}

< 422 Unprocessable Entity, after 336 ms
< Content-Type: application/problem+json

{"title":"Validation failed","status":422,"errors":[{"field":"title","message":"Required."}]}
```

- **Sent:** 2026-12-30 01:52:11 UTC
````

Fetchly needs Python 3.11 or later and no other package. It works with every test runner and assertion library.

## Send a request

```python
api.get("products/{id}", path={"id": 1})  # /api/products/1
api.get("products", query={"category": "Bags", "limit": 5})  # a list repeats the name
api.post("todos", json=todo)  # also dataclasses, dates and enums
api.post("form", form={"name": "Ann"})
api.post("uploads", files={"file": fetchly.File("note.txt", b"hello", "text/plain")})
api.get("products", headers={"Authorization": f"Bearer {token}"})  # or for all, in Client
api.get("delay/100", timeout=5)  # seconds, for the whole request
fetchly.get("https://practice-automation.o0lp.com/api/health")  # without a client
```

- **`AsyncClient`** has the same methods with `await`.
- **`basic_auth(user, password)`** writes the value of an `Authorization` header.
- **The base address keeps its path.** `https://shop.test/api` and `/products` become `https://shop.test/api/products`.
- **A mistake in a path parameter is an error,** because an empty one would silently call another address.

## Check the response

| Part | What it is |
|---|---|
| `status`, `ok`, `reason` | `201`, whether it is 2xx, and `"Created"` |
| `text`, `body`, `json()` | The body as text, as bytes, and read as JSON |
| `data()` | The JSON of a 2xx or 409 response, and `None` for all others |
| `headers`, `url`, `elapsed` | Headers in any case, the address after redirects, and seconds |
| `to_bug_report(expected)`, `to_curl()` | The report, or only the command that repeats the request |
| `ensure_success()` | For setup calls: raises `StatusError` with the report when the status isn't 2xx |

A 404 or 500 is an ordinary response. Only a request without a response raises an error: `RequestError`, or `RequestTimeoutError` when time ran out.

## Record every request of a test

```python
with fetchly.record() as exchanges:
    run_the_checkout()

print(exchanges[-1].to_bug_report())
```

It also has requests that got no response. Tests that run at the same time don't see each other's requests.

## What is masked

Reports mask values by **name**: headers such as `Authorization` and `Cookie`, query values, JSON properties and form fields such as `password` and `access_token`. Not masked are URL paths, secrets under another name, and personal data. Masking is a safety net, so use test accounts and look at a report before it leaves your team.

Replace `[REDACTED]` before you run a command. Bodies are cut after 4096 characters, and the report says so.

## Good to know

- **Nothing happens by itself:** no retries, no log and no cookies between requests.
- **Redirects** are followed, up to 50. `Authorization` is not sent along, and neither are other secret headers to another site. Turn it off with `follow_redirects=False`.
- **Proxies** come from the system, such as `HTTPS_PROXY` and `NO_PROXY`.
- **Each request opens a connection of its own,** over HTTP/1.1. This is a tool for tests of behavior, not of load.
- **For unit tests without a network,** give the client a function: `fetchly.Client("https://shop.test", transport=lambda request, timeout: fetchly.Reply(200, b"{}"))`.

## Working on it

```shell
cd python
pip install -e . --group dev
ruff format --check && ruff check && mypy && pytest
```

[`spec/`](https://github.com/o0lp/fetchly/tree/main/spec) has the cases that Fetchly must pass in every language. Read it before you change how a request is built or what a report says.

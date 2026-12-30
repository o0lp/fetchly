# Fetchly for Python

HTTP for API tests. A failed call becomes a bug report that you can paste into Jira, Azure Boards or a GitHub issue as it is.

> **Not released yet.** The package will be `o0lp-fetchly` on PyPI. Until then, install it from a copy of this repository with `pip install ./python`.

```python
import fetchly

shop = fetchly.Client("https://shop.test/api", headers={"Authorization": f"Bearer {token}"})


def test_order_is_created():
    response = shop.post("orders", json={"item": "chair", "quantity": 2})

    assert response.status == 201, response.to_bug_report("201 Created")
    assert response.json()["item"] == "chair"
```

When that fails, the message has everything that a developer needs:

````markdown
# POST https://shop.test/api/orders: 500 Internal Server Error

## Steps to reproduce

Send this request:

```shell
curl 'https://shop.test/api/orders' \
  -H 'Authorization: [REDACTED]' \
  -H 'Content-Type: application/json; charset=utf-8' \
  --data-raw '{"item":"chair","quantity":2}'
```

## Expected result

201 Created

## Actual result

500 Internal Server Error

```text
> POST https://shop.test/api/orders
> Authorization: [REDACTED]
> Content-Type: application/json; charset=utf-8

{"item":"chair","quantity":2}

< 500 Internal Server Error, after 84 ms
< Content-Type: application/json; charset=utf-8

{"error":"no stock"}
```

- **Sent:** 2026-12-30 14:03:11 UTC
````

Fetchly needs Python 3.11 or later and no other package. It works with every test runner and assertion library.

## Send a request

```python
shop.get("orders/{id}", path={"id": 42})  # /api/orders/42
shop.get("orders", query={"status": ["new", "paid"]})  # ?status=new&status=paid
shop.post("orders", json=order)  # also dataclasses, dates and enums
shop.post("login", form={"user": "tester", "password": password})
shop.post("photos", files={"photo": fetchly.File("chair.png", content, "image/png")})
shop.get("report", timeout=5)  # seconds, for the whole request
fetchly.get("https://shop.test/health")  # without a client
```

- **`AsyncClient`** has the same methods with `await`.
- **`basic_auth(user, password)`** writes the value of an `Authorization` header.
- **The base address keeps its path.** `https://shop.test/api` and `/orders` become `https://shop.test/api/orders`.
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

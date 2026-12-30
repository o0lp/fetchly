"""HTTP for API tests, with failures that can be pasted into a bug tracker as they are."""

from ._client import (
    AsyncClient,
    Client,
    File,
    Headers,
    Options,
    RequestError,
    RequestTimeoutError,
    Response,
    StatusError,
    basic_auth,
)
from ._exchange import Exchange, record
from ._transport import Reply, Request, Transport

__all__ = [
    "AsyncClient",
    "Client",
    "Exchange",
    "File",
    "Headers",
    "Options",
    "Reply",
    "Request",
    "RequestError",
    "RequestTimeoutError",
    "Response",
    "StatusError",
    "Transport",
    "basic_auth",
    "delete",
    "get",
    "head",
    "patch",
    "post",
    "put",
    "record",
    "request",
]

_client = Client()
request = _client.request
get = _client.get
post = _client.post
put = _client.put
patch = _client.patch
delete = _client.delete
head = _client.head

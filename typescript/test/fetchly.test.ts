import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { once } from "node:events";
import { mkdtempSync, readFileSync, rmSync } from "node:fs";
import http from "node:http";
import https from "node:https";
import net, { type AddressInfo } from "node:net";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, before, beforeEach, describe, test } from "node:test";
import { inspect } from "node:util";
import zlib from "node:zlib";
import * as fetchly from "../src/index.ts";

/** What the shared cases can't hold: the network, errors, recording and what TypeScript has of its own. */

const { Client, record, RequestError, RequestTimeoutError, StatusError } = fetchly;

interface Seen {
    method: string;
    path: string;
    headers: http.IncomingHttpHeaders;
    body: Buffer;
}

let seen: Seen[] = [];

const answer: http.RequestListener = async (request, response) => {
    const chunks: Buffer[] = [];
    for await (const chunk of request) chunks.push(chunk);
    const body = Buffer.concat(chunks);
    const path = request.url ?? "";
    seen.push({ method: request.method ?? "", path, headers: request.headers, body });
    const [action, status, target] = path.replace(/\?.*/, "").slice(1).split("/");
    if (action === "redirect")
        response.writeHead(Number(status), { Location: target?.replaceAll("%7C", "/") }).end();
    else if (action === "loop") response.writeHead(302, { Location: "/loop" }).end();
    else if (action === "drip") {
        response.writeHead(200, { "Content-Length": "1000" });
        const timer = setInterval(() => response.write("x"), 30);
        response.on("close", () => clearInterval(timer));
    } else if (action === "short") {
        response.writeHead(200, { "Content-Length": "10" });
        response.write("abc", () => response.destroy());
    } else if (action === "cookies") response.writeHead(200, { "Set-Cookie": ["a=1", "b=2"] }).end();
    else if (action === "zip")
        response.writeHead(200, { "Content-Encoding": "gzip" }).end(zlib.gzipSync("unpacked"));
    else response.writeHead(200).end(body);
};

async function start<T extends net.Server>(server: T): Promise<number> {
    server.listen(0, "127.0.0.1");
    await once(server, "listening");
    return (server.address() as AddressInfo).port;
}

const direct = () => {
    for (const name of ["http_proxy", "https_proxy", "no_proxy"])
        for (const variant of [name, name.toUpperCase()]) delete process.env[variant];
};

const stub = (
    status = 200,
    body?: string | Uint8Array,
    headers?: Record<string, string>,
    options: fetchly.ClientOptions = {},
) => new Client("https://shop.test", { ...options, transport: () => ({ status, body, headers }) });

beforeEach(() => {
    seen = [];
    direct();
});

describe("over the network", () => {
    const server = http.createServer(answer);
    let url: string;
    before(async () => {
        url = `http://127.0.0.1:${await start(server)}`;
    });
    after(() => {
        server.closeAllConnections();
        server.close();
    });

    for (const method of ["get", "post", "put", "patch", "delete", "head"] as const)
        test(`${method} reaches the server`, async () => {
            const response = await fetchly[method](`${url}/x`, { headers: { "X-Trace": "7" } });
            assert.deepEqual(
                [response.status, response.ok, response.reason, response.url],
                [200, true, "OK", `${url}/x`],
            );
            assert(response.elapsed > 0);
            assert.deepEqual([seen[0]?.method, seen[0]?.path], [method.toUpperCase(), "/x"]);
            assert.equal(seen[0]?.headers["x-trace"], "7");
            assert.equal(seen[0]?.headers["content-length"], /^p/.test(method) ? "0" : undefined);
        });

    test("a body arrives, with each method", async () => {
        const json = { name: "é", big: "x".repeat(200_000) };
        for (const method of ["get", "post", "delete", "purge"])
            assert.deepEqual((await fetchly.request(method, url, { json })).json(), json);
        assert.equal(seen[3]?.method, "PURGE");
        assert.deepEqual(
            (await fetchly.put(url, { body: Buffer.from([0, 255]) })).body,
            Buffer.from([0, 255]),
        );
    });

    test("an upload arrives", async () => {
        const photo = [new File(["\0\r\n"], 'a"b.png', { type: "image/png" }), new File(["2"], "é.txt")];
        const response = await fetchly.post(url, { form: { title: "é" }, files: { photo } });
        const boundary = seen[0]?.headers["content-type"]?.split("boundary=")[1];
        assert.equal(response.sentBody, undefined);
        assert.equal(
            response.text,
            `--${boundary}\r\nContent-Disposition: form-data; name="title"\r\n\r\né\r\n` +
                `--${boundary}\r\nContent-Disposition: form-data; name="photo"; filename="a%22b.png"\r\n` +
                `Content-Type: image/png\r\n\r\n\0\r\n\r\n` +
                `--${boundary}\r\nContent-Disposition: form-data; name="photo"; filename="é.txt"\r\n` +
                `Content-Type: application/octet-stream\r\n\r\n2\r\n--${boundary}--\r\n`,
        );
    });

    for (const [status, method, following] of [
        [302, "POST", "GET"],
        [303, "PUT", "GET"],
        [302, "PUT", "PUT"],
        [307, "POST", "POST"],
        [301, "HEAD", "HEAD"],
    ] as const)
        test(`${method} after ${status} becomes ${following}`, async () => {
            const response = await fetchly.request(
                method,
                `${url}/redirect/${status}/|end`.replace("|", "%7C"),
                {
                    body: "{}",
                    headers: { Authorization: "x", Cookie: "a=1" },
                },
            );
            assert.deepEqual([response.status, response.url], [200, `${url}/end`]);
            const [, sent] = seen;
            assert.deepEqual([sent?.method, sent?.path], [following, "/end"]);
            assert.equal(sent?.body.toString(), following === "GET" ? "" : "{}");
            assert.equal("content-type" in (sent?.headers ?? {}), following !== "GET");
            assert.equal(sent?.headers.authorization, undefined);
            assert.equal(sent?.headers.cookie, "a=1");
        });

    test("secret headers stay away from another site", async () => {
        const other = url.replace("127.0.0.1", "localhost").replaceAll("/", "%7C");
        const headers = { "X-Api-Key": "hidden", Cookie: "hidden", "X-Trace": "7" };
        // The other name may lead to an address without a server, but then nothing arrives there either.
        await fetchly.get(`${url}/redirect/302/${other}%7Cend`, { headers });
        assert.equal(seen[1]?.headers["x-trace"], "7");
        assert(!JSON.stringify(seen[1]).includes("hidden"));
    });

    test("redirects can be off, and have an end", async () => {
        const client = new Client(url, { followRedirects: false });
        assert.equal((await client.get("redirect/302/%7Cend")).headers.get("location"), "/end");
        seen = [];
        assert.equal((await fetchly.get(`${url}/loop`)).status, 302);
        assert.equal(seen.length, 50);
        // Somewhere else than HTTP is not followed, and stays a response that a test can check.
        assert.equal((await fetchly.get(`${url}/redirect/302/file:%7C%7Cetc`)).status, 302);
    });

    test("a timeout counts for the whole request", async () => {
        const begin = performance.now();
        await record(async (exchanges) => {
            await assert.rejects(fetchly.get(`${url}/drip?token=hidden`, { timeout: 300 }), (error) => {
                assert(error instanceof RequestTimeoutError && error instanceof RequestError);
                assert.equal(
                    error.message,
                    `GET ${url}/drip?token=[REDACTED] got no response within 0.3 seconds.`,
                );
                return true;
            });
            assert.equal(exchanges[0]?.outcome, "no response (TimeoutError: timed out)");
        });
        assert(performance.now() - begin < 2000);
    });

    test("a signal cancels a request", async () => {
        const reason = new Error("enough");
        const stop = new AbortController();
        setTimeout(() => stop.abort(reason), 50);
        await assert.rejects(fetchly.get(`${url}/drip`, { signal: stop.signal }), reason);
        await assert.rejects(fetchly.get(url, { signal: stop.signal }), reason);
        assert.equal(seen.length, 1);
    });

    test("a failed connection is an error with a report", async () => {
        const closed = net.createServer();
        const port = await start(closed);
        closed.close();
        await record(async (exchanges) => {
            await assert.rejects(fetchly.get(`http://127.0.0.1:${port}`), (error) => {
                assert(error instanceof RequestError && !(error instanceof RequestTimeoutError));
                assert.match(
                    error.message,
                    /^GET http:\/\/127\.0\.0\.1:\d+\/ got no response \(Error: .*ECONNREFUSED/,
                );
                assert.equal((error.cause as NodeJS.ErrnoException).code, "ECONNREFUSED");
                return true;
            });
            assert.equal(exchanges[0]?.status, undefined);
            assert.match(exchanges[0]?.toBugReport() ?? "", /## Actual result\n\nno response \(Error: /);
        });
    });

    test("half a response is an error", async () => {
        await assert.rejects(fetchly.get(`${url}/short`), RequestError);
    });

    test("repeated headers are all there", async () => {
        const { headers } = await fetchly.get(`${url}/cookies`);
        assert.equal(headers.get("SET-COOKIE"), "a=1, b=2");
        assert.deepEqual(headers.getSetCookie(), ["a=1", "b=2"]);
    });

    test("a packed body is unpacked", async () => {
        assert.equal((await fetchly.get(`${url}/zip`)).text, "unpacked");
    });

    test("a proxy gets the request and its own login", async () => {
        process.env.http_proxy = url.replace("//", "//me:p%40ss@");
        assert((await fetchly.get("http://user:hidden@shop.test/x?a=1")).ok);
        assert.equal(seen[0]?.path, "http://shop.test/x?a=1");
        assert.equal(seen[0]?.headers.host, "shop.test");
        assert.equal(seen[0]?.headers["proxy-authorization"], fetchly.basicAuth("me", "p@ss"));
        assert.equal(seen[0]?.headers.authorization, undefined);
    });

    test("requests at the same time are all recorded", async () => {
        const client = new Client(url);
        const methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD"];
        await record(async (exchanges) => {
            await Promise.all(methods.map((method) => client.request(method, method)));
            assert.deepEqual(exchanges.map(({ method }) => method).sort(), methods.sort());
        });
    });
});

describe("over HTTPS", () => {
    let server: https.Server;
    let url: string;
    let ca: string;
    before(async () => {
        const folder = mkdtempSync(join(tmpdir(), "fetchly-"));
        const [key, cert] = [join(folder, "key.pem"), join(folder, "cert.pem")];
        const options = ["-subj", "/CN=test", "-addext", "subjectAltName=IP:127.0.0.1", "-days", "2"];
        const files = ["-keyout", key, "-out", cert];
        execFileSync("openssl", ["req", "-x509", "-newkey", "rsa:2048", "-nodes", ...files, ...options], {
            stdio: "pipe",
        });
        ca = readFileSync(cert, "utf8");
        server = https.createServer({ key: readFileSync(key), cert: ca }, answer);
        rmSync(folder, { recursive: true });
        url = `https://127.0.0.1:${await start(server)}`;
    });
    after(() => {
        server.closeAllConnections();
        server.close();
    });

    test("the certificate is checked", async () => {
        assert.equal((await new Client(url, { tls: { ca } }).post("x", { body: "a" })).text, "a");
        await assert.rejects(fetchly.get(url), /got no response \(Error: self-signed certificate/);
        assert((await new Client(url, { tls: { rejectUnauthorized: false } }).get()).ok);
    });

    test("a redirect never leaves HTTPS", async () => {
        const target = url.replace("https", "http").replaceAll("/", "%7C");
        assert.equal((await new Client(url, { tls: { ca } }).get(`redirect/302/${target}`)).status, 302);
        assert.equal(seen.length, 1);
    });

    test("a proxy only gets a tunnel", async () => {
        const asked: string[] = [];
        const proxy = http.createServer().on("connect", (request, inside: net.Socket) => {
            asked.push(request.url ?? "");
            const outside = net.connect(Number(new URL(url).port), "127.0.0.1", () => {
                inside.write("HTTP/1.1 200 OK\r\n\r\n");
                inside.pipe(outside).pipe(inside);
            });
            outside.on("error", () => inside.destroy());
            inside.on("error", () => outside.destroy());
        });
        process.env.https_proxy = `http://127.0.0.1:${await start(proxy)}`;
        assert.equal((await new Client(url, { tls: { ca } }).post("", { body: "a" })).text, "a");
        assert.deepEqual(asked, [new URL(url).host]);
        proxy.close();
    });
});

test("values in an address", async () => {
    const response = await stub().get("{id}", {
        path: { id: 7 },
        query: { on: true, size: [1, 2.5], none: null },
    });
    assert.equal(response.url, "https://shop.test/7?on=true&size=1&size=2.5&none=");
});

test("a value becomes JSON as JSON.stringify writes it", async () => {
    const response = await stub().post("x", { json: [{ due: new Date(0), left: undefined }] });
    assert.equal(response.sentBody, '[{"due":"1970-01-01T00:00:00.000Z"}]');
    await assert.rejects(stub().post("x", { json: { price: NaN } }), /JSON has no NaN, which is in 'price'/);
    await assert.rejects(stub().post("x", { json: () => 1 }), /JSON has no function/);
});

test("a header of the request wins", async () => {
    const client = stub(200, "", {}, { headers: { "X-Trace": "client", Accept: "a" } });
    const text = String((await client.get("", { headers: { "x-trace": "request" } })).exchange);
    assert(
        text.includes("> x-trace: request\n") && text.includes("> Accept: a\n") && !text.includes("client"),
    );
});

test("a bad header never shows its value", async () => {
    for (const value of ["hidden\r\nX: 1", "hidden€"])
        await assert.rejects(stub().get("", { headers: { "X-Key": value } }), (error: Error) => {
            assert.match(error.message, /'X-Key'/);
            assert(!inspect(error).includes("hidden"));
            return true;
        });
});

test("mistakes are errors", async () => {
    const client = stub();
    const mistakes: [() => Promise<unknown>, RegExp][] = [
        [() => client.get("", { jsn: {} } as object), /no option 'jsn'/],
        [() => client.post("", { json: {}, form: { a: "1" } }), /json and form/],
        [() => client.get("", { timeout: 0 }), /timeout/],
        [() => client.get("", { timeout: NaN }), /timeout/],
        [() => client.request("GET /x"), /method/],
        [() => client.get("", { headers: { "a b": "1" } }), /name/],
        [() => fetchly.get("orders"), /http:\/\//],
        [() => client.get("localhost:5000/orders"), /address of its own/],
        [() => fetchly.get("https:///x"), /not valid/],
    ];
    for (const [call, message] of mistakes) await assert.rejects(call, message);
    assert.throws(() => new Client("", { timeout: -1 }), RangeError);
});

test("text follows the charset", async () => {
    const latin = { "content-type": "text/plain; charset=ISO-8859-1" };
    assert.equal((await stub(200, Buffer.from("é", "latin1"), latin).get()).text, "é");
    assert.equal((await stub(200, "\ufeffé").get()).text, "é");
    assert.equal((await stub(200, "é", { "Content-Type": "text/plain; charset=unknown" }).get()).text, "é");
});

test("ensureSuccess throws the report", async () => {
    const passed = await stub(204).get();
    assert.equal(passed.ensureSuccess(), passed);
    const failed = await stub(409, "taken").get("users");
    assert.throws(
        () => failed.ensureSuccess(),
        (error) => {
            assert(error instanceof StatusError);
            assert(error.message.startsWith("GET https://shop.test/users returned 409 Conflict in "));
            assert(error.message.includes("\n\n# GET https://shop.test/users: 409 Conflict\n"));
            assert(error.message.includes("\ntaken\n"));
            assert.equal(error.response, failed);
            return true;
        },
    );
});

test("nothing shows a secret by accident", async () => {
    const client = new Client("https://me:hidden@shop.test", {
        headers: { Authorization: "hidden" },
        transport: () => ({ status: 299, body: '{"token":"hidden"}', headers: { "Set-Cookie": "hidden" } }),
    });
    const response = await client.post("a?key=hidden", { json: { password: "hidden" }, timeout: Infinity });
    assert(!inspect([response, response.exchange, client], { depth: 9 }).includes("hidden"));
    assert(!JSON.stringify(response.exchange).includes("hidden"));
    assert.equal(inspect(response), "<Response <POST https://shop.test/a?key=[REDACTED]: 299>>");
});

test("a long body is cut, and a secret at the cut stays out", async () => {
    const body = `{"a":"${"x".repeat(4070)}","token":"hidden-secret"}`;
    const response = await stub(200, body).post("", { body });
    assert(!response.toBugReport().includes("hid"));
    assert(response.toCurl().endsWith("\n# The body is longer than this and was cut."));
    assert(String(response.exchange).includes(`... (${body.length} characters in total)`));
});

test("masking is fast", async () => {
    const begin = performance.now();
    for (const body of ['"'.repeat(4096), `"a":"${"\\".repeat(4090)}`, "a=".repeat(2048), "&".repeat(4096)])
        (await stub(200, body).get()).toBugReport();
    assert(performance.now() - begin < 2000);
});

test("a recording has every request of its own test", async () => {
    const client = stub();
    const outer: string[] = [];
    await client.get("before");
    const result = await record(
        async (first) => {
            await client.get("one");
            await record(async (second) => {
                await client.get("two");
                assert.deepEqual(
                    second.map(({ address }) => address),
                    ["https://shop.test/two"],
                );
            });
            await client.get("three");
            assert.deepEqual(
                first.map(({ address }) => address),
                outer,
            );
            return "done";
        },
        ({ address }) => outer.push(address),
    );
    await client.get("after");
    assert.equal(result, "done");
    assert.deepEqual(outer, ["https://shop.test/one", "https://shop.test/three"]);
});

test("a setup can record everything outside of record", async () => {
    const client = stub();
    const seen: string[] = [];
    const stop = fetchly.recordAll(({ address }) => seen.push(address));
    await client.get("one");
    await record(() => client.get("two"));
    stop();
    await client.get("three");
    assert.deepEqual(seen, ["https://shop.test/one"]);
});

test("a stub that never answers ends in time", async () => {
    const client = new Client("https://shop.test", { transport: () => new Promise(() => {}) });
    await assert.rejects(client.get("", { timeout: 20 }), RequestTimeoutError);
});

test("basicAuth", () => {
    assert.equal(fetchly.basicAuth("me", "pä:ss"), `Basic ${Buffer.from("me:pä:ss").toString("base64")}`);
    assert.throws(() => fetchly.basicAuth("a:b", "c"), TypeError);
});

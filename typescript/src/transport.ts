/** Sends one request over the network with the HTTP client of Node.js. */

import http from "node:http";
import https from "node:https";
import zlib from "node:zlib";
import { parse } from "./address.ts";
import type { Pairs } from "./exchange.ts";
import { isSensitive } from "./redaction.ts";

const MAX_REDIRECTS = 50;

/** What is sent: the finished address, the headers and the body. */
export interface Request {
    readonly method: string;
    readonly url: string;
    readonly headers: Pairs;
    readonly body?: Uint8Array | undefined;
}

/** What came back. A stub in a unit test returns one of these. */
export interface Reply {
    readonly status: number;
    readonly body?: Uint8Array | string | undefined;
    readonly headers?: Pairs | Readonly<Record<string, string>> | undefined;
    /** The text beside the status. By default, the usual one. */
    readonly reason?: string | undefined;
    /** The address after redirects. By default, the one of the request. */
    readonly url?: string | undefined;
}

/** Sends a request, and stops when the signal is aborted. */
export type Transport = (request: Request, signal: AbortSignal) => Reply | PromiseLike<Reply>;

/** Certificates in PEM format. */
export interface Tls {
    /** The authorities to trust, for a server with a certificate of its own. */
    readonly ca?: string | string[];
    /** The certificate and the key that the client shows. */
    readonly cert?: string;
    readonly key?: string;
    readonly passphrase?: string;
    /** Set it to false to accept any certificate. Only do that for a test server. */
    readonly rejectUnauthorized?: boolean;
}

/** Sends requests over HTTP/1.1, without cookies, and through the proxy in HTTPS_PROXY, HTTP_PROXY and NO_PROXY. */
export function networkTransport(followRedirects: boolean, tls: Tls): Transport {
    return async (request, signal) => {
        for (let count = 1; ; count++) {
            const reply = await send(request, signal, tls);
            const next = followRedirects && count < MAX_REDIRECTS ? follow(request, reply) : undefined;
            if (!next) return reply;
            request = next;
        }
    };
}

type FullReply = Reply & { headers: Pairs; body: Uint8Array };

function send(request: Request, signal: AbortSignal, tls: Tls): Promise<FullReply> {
    return new Promise((resolve, reject) => {
        const url = new URL(request.url);
        const isSafe = url.protocol === "https:";
        // A new connection for each request, so that a server that closed an old one never fails a test.
        const settings = { keepAlive: false, proxyEnv: process.env };
        const agent = isSafe ? new https.Agent({ ...settings, ...tls }) : new http.Agent(settings);
        const headers: http.OutgoingHttpHeaders = Object.fromEntries(request.headers);
        const names = request.headers.map(([name]) => name.toLowerCase());
        if (
            (request.body || !/^(GET|HEAD|DELETE|OPTIONS)$/.test(request.method)) &&
            !names.includes("content-length") &&
            !names.includes("transfer-encoding")
        )
            headers["Content-Length"] = request.body?.length ?? 0;
        const call = (isSafe ? https : http).request(url, {
            method: request.method,
            agent,
            signal,
            auth: null, // A user name in the address is not sent. See basicAuth.
            headers,
        });
        call.on("error", reject);
        call.on("response", (response) => {
            const chunks: Buffer[] = [];
            response.on("data", (chunk) => chunks.push(chunk));
            response.on("error", reject);
            response.on("end", () => {
                const headers: [string, string][] = [];
                for (let index = 0; index < response.rawHeaders.length; index += 2)
                    headers.push([response.rawHeaders[index] ?? "", response.rawHeaders[index + 1] ?? ""]);
                try {
                    const body = unpack(Buffer.concat(chunks), response.headers["content-encoding"]);
                    resolve({
                        status: response.statusCode ?? 0,
                        reason: response.statusMessage,
                        headers,
                        body,
                        url: request.url,
                    });
                } catch (error) {
                    reject(error);
                }
            });
        });
        call.end(request.body);
    });
}

/** Fetchly doesn't ask for a packed body, but a test can, and some servers never listen. */
function unpack(body: Buffer, encoding: string | undefined): Uint8Array {
    if (!body.length) return body;
    switch (encoding?.trim().toLowerCase()) {
        case "gzip":
        case "x-gzip":
            return zlib.gunzipSync(body);
        case "br":
            return zlib.brotliDecompressSync(body);
        case "deflate":
            return zlib.inflateSync(body);
        default:
            return body;
    }
}

function follow(request: Request, reply: FullReply): Request | undefined {
    const { status } = reply;
    const location = reply.headers.find(([name]) => /^location$/i.test(name))?.[1];
    if (![300, 301, 302, 303, 307, 308].includes(status) || !location) return undefined;
    // A server can send a letter such as é, which Node.js reads byte by byte.
    const address = Buffer.from(location, "latin1").toString();
    const before = new URL(request.url);
    const after = parse(address, request.url);
    // As in .NET: never from a safe connection to one that others can read.
    if (after.protocol !== "https:" && (after.protocol !== "http:" || before.protocol === "https:"))
        return undefined;
    const becomesGet =
        (request.method === "POST" && status <= 302) || (request.method !== "HEAD" && status === 303);
    const headers = request.headers.filter(
        ([name]) =>
            !/^(authorization|host)$/i.test(name) &&
            (before.origin === after.origin || !isSensitive(name)) &&
            !(becomesGet && /^content-/i.test(name)),
    );
    return becomesGet
        ? { method: "GET", url: after.href, headers }
        : { ...request, url: after.href, headers };
}

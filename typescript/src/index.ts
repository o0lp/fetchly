/** An HTTP client for API tests. Every failure is a finished bug report. */

import { randomBytes } from "node:crypto";
import { STATUS_CODES } from "node:http";
import { inspect } from "node:util";
import { buildAddress, escape, toPairs, type Value, type Values } from "./address.ts";
import {
    currentRecorder,
    decode,
    describeError,
    describeField,
    Exchange,
    mediaType,
    type Pairs,
    type Received,
    type Sent,
} from "./exchange.ts";
import { maskAddress } from "./redaction.ts";
import { networkTransport, type Reply, type Request, type Tls, type Transport } from "./transport.ts";

export { Exchange, record, recordAll } from "./exchange.ts";
export type { Pairs, Reply, Request, Tls, Transport, Value, Values };

const METHOD_OR_HEADER = /^[!#$%&'*+.^_`|~0-9A-Za-z-]+$/;
const BAD_HEADER_VALUE = /[\0\r\n]|[^\x00-\xff]/;
const OPTIONS = ["path", "query", "headers", "json", "body", "form", "files", "timeout", "signal"];
const LONGEST_TIMER = 2 ** 31 - 1;

/** What a request can have. All of it is optional. */
export interface RequestOptions {
    /** The values of `{names}` in the route. They are escaped. */
    path?: Readonly<Record<string, string | number | bigint>> | undefined;
    /** Query parameters. They are escaped. A list repeats the name, and null sends an empty value. */
    query?: Values | undefined;
    headers?: Readonly<Record<string, string>> | undefined;
    /** A value to send as JSON. Null is no body. */
    json?: unknown;
    /** A finished body. A text is sent as JSON, unless a Content-Type header says otherwise. */
    body?: string | Uint8Array | undefined;
    /** Fields of a form. */
    form?: Values | undefined;
    /** Files to upload, by the name of their field. `form` can be sent along. */
    files?: Readonly<Record<string, File | readonly File[]>> | undefined;
    /** Milliseconds for the whole request, with redirects and the body. Infinity is no limit. */
    timeout?: number | undefined;
    /** Cancels the request, which then throws the reason of the signal. */
    signal?: AbortSignal | undefined;
}

export interface ClientOptions {
    /** Headers of every request. A header of a request takes the place of the same one here. */
    headers?: Readonly<Record<string, string>> | undefined;
    /** Milliseconds for a whole request. The default is 100 seconds. */
    timeout?: number | undefined;
    followRedirects?: boolean | undefined;
    /** Certificates, for a server with one of its own. */
    tls?: Tls | undefined;
    /** Answers the requests without a network, in a unit test. */
    transport?: Transport | undefined;
}

/** No response arrived. The cause is the error of the network. */
export class RequestError extends Error {
    override name = "RequestError";
}

/** No complete response arrived in time. */
export class RequestTimeoutError extends RequestError {
    override name = "RequestTimeoutError";
}

/** The status was not 2xx. The message has a bug report, in which sensitive values are masked by name. */
export class StatusError extends Error {
    override name = "StatusError";
    readonly response: Response;

    constructor(message: string, response: Response) {
        super(message);
        this.response = response;
    }
}

/** What came back. A 404 or 500 is an ordinary response, because a test may want to check it. */
export class Response {
    readonly status: number;
    /** The text beside the status, such as `Not Found`. */
    readonly reason: string;
    /** The headers, in any case. `getSetCookie()` lists cookies one by one. */
    readonly headers: Headers;
    readonly body: Uint8Array;
    /** The address of the response, after redirects. */
    readonly url: string;
    /** Milliseconds until the whole response was there. */
    readonly elapsed: number;
    /** The body of the request. Undefined for an upload. */
    readonly sentBody: string | undefined;
    /** The request and this response as text, with sensitive values masked by name. */
    readonly exchange: Exchange;

    constructor(sent: Sent, received: Received, url: string) {
        this.status = received.status;
        this.reason = received.reason;
        this.headers = new Headers(
            received.headers.map(([name, value]) => [name, value] as [string, string]),
        );
        this.body = received.body;
        this.url = url;
        this.elapsed = sent.elapsed;
        this.sentBody = sent.body && !sent.parts.length ? decode(sent.body, undefined) : undefined;
        this.exchange = new Exchange(sent.parts.length ? { ...sent, body: undefined } : sent, received);
    }

    /** Whether the status is 2xx. */
    get ok(): boolean {
        return this.status >= 200 && this.status < 300;
    }

    /** The body as text. */
    get text(): string {
        return decode(this.body, this.#type.charset);
    }

    get #type() {
        return mediaType([["content-type", this.headers.get("content-type") ?? ""]]);
    }

    /** Reads the body as JSON, whatever the status is. The type is not checked. */
    json<T = any>(): T {
        return JSON.parse(this.text);
    }

    /**
     * Reads the body as JSON when it holds the result, and returns undefined otherwise.
     *
     * That is with a 2xx or 409 status, and not for a page, plain text or a PDF. So a test can check the status
     * first, without an error from an answer that isn't JSON.
     */
    data<T = any>(): T | undefined {
        const isOther = ["text/html", "text/plain", "application/pdf"].includes(this.#type.type ?? "");
        return (this.ok || this.status === 409) && !isOther && this.text.trim() ? this.json<T>() : undefined;
    }

    /**
     * Writes a bug report in Markdown that can be pasted into a work item without editing.
     *
     * `expected` is what should have happened, such as `201 Created`. By default, a successful status.
     */
    toBugReport(expected?: string): string {
        return this.exchange.toBugReport(expected);
    }

    /** Writes a curl command that sends the same request. Replace the masked values before you run it. */
    toCurl(): string {
        return this.exchange.toCurl();
    }

    /** Throws a StatusError with a bug report when the status isn't 2xx. Use it for setup calls. */
    ensureSuccess(): this {
        if (this.ok) return this;
        const { method, address, outcome } = this.exchange;
        const summary = `${method} ${address} returned ${outcome} in ${Math.round(this.elapsed)} ms`;
        throw new StatusError(`${summary}\n\n${this.toBugReport()}`, this);
    }

    /** @internal */
    [inspect.custom](): string {
        return `<Response ${inspect(this.exchange)}>`;
    }
}

/**
 * Sends requests to one service.
 *
 * The base URL keeps its path: `https://shop.test/api` and `/orders` become `https://shop.test/api/orders`.
 */
export class Client {
    readonly #baseUrl: string | undefined;
    readonly #headers: Readonly<Record<string, string>>;
    readonly #timeout: number;
    readonly #transport: Transport;

    constructor(baseUrl?: string, options: ClientOptions = {}) {
        this.#baseUrl = baseUrl;
        this.#headers = { ...options.headers };
        this.#timeout = checkTimeout(options.timeout ?? 100_000);
        this.#transport =
            options.transport ?? networkTransport(options.followRedirects ?? true, options.tls ?? {});
    }

    /**
     * Sends a request and returns the response, also when its status is an error.
     *
     * Throws a RequestError when no response arrives.
     */
    async request(method: string, route = "", options: RequestOptions = {}): Promise<Response> {
        const { request, parts } = await build(this.#baseUrl, this.#headers, method, route, options);
        const timeout = checkTimeout(options.timeout ?? this.#timeout);
        options.signal?.throwIfAborted();
        const start = performance.now();
        const describe = (): Sent => ({
            ...request,
            body: request.body,
            parts,
            elapsed: performance.now() - start,
        });
        let reply;
        try {
            reply = await sendInTime(this.#transport, request, timeout, options.signal);
        } catch (error) {
            const sent = describe();
            currentRecorder()?.(new Exchange(parts.length ? { ...sent, body: undefined } : sent, { error }));
            if (options.signal?.aborted) throw error;
            const call = `${request.method} ${maskAddress(request.url)} got no response`;
            if (error instanceof TimeIsUp)
                throw new RequestTimeoutError(`${call} within ${timeout / 1000} seconds.`, { cause: error });
            throw new RequestError(`${call} (${describeError(error)}).`, { cause: error });
        }
        const headers = Array.isArray(reply.headers) ? reply.headers : Object.entries(reply.headers ?? {});
        const received = {
            status: reply.status,
            reason: reply.reason ?? STATUS_CODES[reply.status] ?? "",
            headers: headers as Pairs,
            body: typeof reply.body === "string" ? Buffer.from(reply.body) : (reply.body ?? new Uint8Array()),
        };
        const response = new Response(describe(), received, reply.url ?? request.url);
        currentRecorder()?.(response.exchange);
        return response;
    }

    get(route?: string, options?: RequestOptions): Promise<Response> {
        return this.request("GET", route, options);
    }

    post(route?: string, options?: RequestOptions): Promise<Response> {
        return this.request("POST", route, options);
    }

    put(route?: string, options?: RequestOptions): Promise<Response> {
        return this.request("PUT", route, options);
    }

    patch(route?: string, options?: RequestOptions): Promise<Response> {
        return this.request("PATCH", route, options);
    }

    delete(route?: string, options?: RequestOptions): Promise<Response> {
        return this.request("DELETE", route, options);
    }

    head(route?: string, options?: RequestOptions): Promise<Response> {
        return this.request("HEAD", route, options);
    }
}

/** Writes the value of an Authorization header for a user name and a password. */
export function basicAuth(user: string, password: string): string {
    if (user.includes(":")) throw new TypeError("A user name cannot contain a colon.");
    return `Basic ${Buffer.from(`${user}:${password}`).toString("base64")}`;
}

class TimeIsUp extends Error {
    override name = "TimeoutError";
}

async function sendInTime(
    transport: Transport,
    request: Request,
    timeout: number,
    signal: AbortSignal | undefined,
): Promise<Reply> {
    const stop = new AbortController();
    let end = (_: unknown) => {};
    const ended = new Promise<never>((_, reject) => (end = reject));
    const finish = (reason: unknown) => {
        end(reason);
        stop.abort(reason);
    };
    const cancel = () => finish(signal?.reason);
    signal?.addEventListener("abort", cancel);
    const timer = timeout <= LONGEST_TIMER && setTimeout(() => finish(new TimeIsUp("timed out")), timeout);
    try {
        // Also a stub that never answers has to end.
        return await Promise.race([(async () => transport(request, stop.signal))(), ended]);
    } finally {
        if (timer) clearTimeout(timer);
        signal?.removeEventListener("abort", cancel);
    }
}

async function build(
    baseUrl: string | undefined,
    defaults: Readonly<Record<string, string>>,
    method: string,
    route: string,
    options: RequestOptions,
): Promise<{ request: Request; parts: string[] }> {
    // The compiler finds a typing mistake, but only in TypeScript.
    const unknown = Object.keys(options).find((name) => !OPTIONS.includes(name));
    if (unknown) throw new TypeError(`A request has no option '${unknown}'. It has ${OPTIONS.join(", ")}.`);
    if (!METHOD_OR_HEADER.test(method)) throw new TypeError("The method is not a valid HTTP method.");
    const url = buildAddress(baseUrl, route, options.path, options.query);

    // A header of the request takes the place of the same one of the client.
    const headers = new Map<string, [string, string]>();
    for (const [name, value] of [...Object.entries(defaults), ...Object.entries(options.headers ?? {})]) {
        // The value stays out of the message, because it can be a secret.
        if (!METHOD_OR_HEADER.test(name)) throw new TypeError("A header has a name that is not valid.");
        if (typeof value !== "string" || BAD_HEADER_VALUE.test(value))
            throw new TypeError(`The header '${name}' has a value that cannot be sent.`);
        headers.set(name.toLowerCase(), [name, value]);
    }

    const { body, type, parts = [] } = await buildBody(options);
    const ownType = headers.get("content-type");
    if (options.files && ownType)
        throw new TypeError(
            "Content-Type cannot be set for an upload, because it has to contain the boundary.",
        );
    headers.delete("content-type");
    const pairs: Pairs = [
        ...headers.values(),
        ...(ownType ? [ownType] : type ? [["Content-Type", type] as const] : []),
    ];
    return { request: { method: method.toUpperCase(), url, headers: pairs, body }, parts };
}

interface Body {
    body?: Uint8Array;
    type?: string;
    parts?: string[];
}

async function buildBody(options: RequestOptions): Promise<Body> {
    const given = (["json", "body", "form", "files"] as const).filter(
        (name) => (options[name] ?? null) !== null,
    );
    if (given.length > 1 && given.join() !== "form,files")
        throw new TypeError(`A request has one body, and not ${given.join(" and ")} together.`);
    const form = toPairs(options.form);
    if (options.files) return buildUpload(form, options.files);
    if (options.form) {
        const encoded = form.map((pair) => pair.map((text) => escape(text).replaceAll("%20", "+")).join("="));
        return { body: Buffer.from(encoded.join("&")), type: "application/x-www-form-urlencoded" };
    }
    if (options.body instanceof Uint8Array) return { body: options.body, type: "application/octet-stream" };
    const text = options.body ?? toJson(options.json);
    return text === undefined ? {} : { body: Buffer.from(text), type: "application/json; charset=utf-8" };
}

function toJson(value: unknown): string | undefined {
    if (value === null || value === undefined) return undefined;
    if (typeof value === "function" || typeof value === "symbol")
        throw new TypeError(`JSON has no ${typeof value}.`);
    return JSON.stringify(value, (name, item) => {
        // JSON.stringify would silently send null.
        if (typeof item === "number" && !Number.isFinite(item))
            throw new TypeError(`JSON has no ${item}${name && `, which is in '${name}'`}.`);
        return item;
    });
}

async function buildUpload(
    form: [string, string][],
    files: NonNullable<RequestOptions["files"]>,
): Promise<Body> {
    const listed = Object.entries(files).flatMap(([field, value]) =>
        (value instanceof File ? [value] : value).map((file) => ({
            field,
            file,
            type: file.type || "application/octet-stream",
        })),
    );
    if (!form.length && !listed.length) return {};
    const boundary = `fetchly-${randomBytes(16).toString("hex")}`;
    // Quoting follows the WHATWG form-data rules that browsers use.
    const quote = (value: string) =>
        `"${value.replaceAll("\r", "%0D").replaceAll("\n", "%0A").replaceAll('"', "%22")}"`;
    const start = (name: string) => `--${boundary}\r\nContent-Disposition: form-data; name=${quote(name)}`;
    const content: Uint8Array[] = form.map(([name, value]) =>
        Buffer.from(`${start(name)}\r\n\r\n${value}\r\n`),
    );
    for (const { field, file, type } of listed)
        content.push(
            Buffer.from(`${start(field)}; filename=${quote(file.name)}\r\nContent-Type: ${type}\r\n\r\n`),
            new Uint8Array(await file.arrayBuffer()),
            Buffer.from("\r\n"),
        );
    content.push(Buffer.from(`--${boundary}--\r\n`));
    return {
        body: Buffer.concat(content),
        type: `multipart/form-data; boundary=${boundary}`,
        parts: [
            ...form.map(([name, value]) => describeField(name, value)),
            ...listed.map(({ field, file, type }) => `${field}=@${file.name};type=${type}`),
        ],
    };
}

function checkTimeout(timeout: number): number {
    if (!(timeout > 0)) throw new RangeError("A timeout must be more than 0. Infinity is no limit.");
    return timeout;
}

const shared = new Client();

/** Sends one request without a client of its own, so the route has to be a full address. */
export const request = shared.request.bind(shared);
export const get = shared.get.bind(shared);
export const post = shared.post.bind(shared);
export const put = shared.put.bind(shared);
export const patch = shared.patch.bind(shared);
export const head = shared.head.bind(shared);
const remove = shared.delete.bind(shared);
export { remove as delete };

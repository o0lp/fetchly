/** A request with what came back, as text for a log or a bug report. The texts are in spec/. */

import { AsyncLocalStorage } from "node:async_hooks";
import { inspect } from "node:util";
import { isSensitiveField, MASK, maskAddress, maskBody, maskHeader } from "./redaction.ts";

const MAX_BODY_LENGTH = 4096;
const TEXT_TYPE = /^text\/|json|xml|javascript|x-www-form-urlencoded|graphql|yaml/i;

export type Pairs = readonly (readonly [string, string])[];

/** What an exchange is made of, before anything is masked. */
export interface Sent {
    readonly method: string;
    readonly url: string;
    readonly headers: Pairs;
    readonly body: Uint8Array | undefined;
    /** The fields and files of an upload, as curl writes them. */
    readonly parts: readonly string[];
    readonly elapsed: number;
}

export interface Received {
    readonly status: number;
    readonly reason: string;
    readonly headers: Pairs;
    readonly body: Uint8Array;
}

/**
 * One request and its response, or the reason why there is none.
 *
 * Sensitive values are masked when it is created, so it never holds them. They are found by name: headers, query
 * values, JSON properties and form fields. URL paths and other text are not masked.
 */
export class Exchange {
    readonly method: string;
    /** The address that was requested, before any redirect. */
    readonly address: string;
    /** The status, or undefined when no response arrived. */
    readonly status: number | undefined;
    /** What happened, for example `500 Internal Server Error`. */
    readonly outcome: string;
    /** Milliseconds until the whole response was there, or until the request failed. */
    readonly elapsed: number;
    readonly #sentAt: string;
    readonly #parts: readonly string[];
    readonly #sent: Described;
    readonly #received: Described | undefined;

    constructor(sent: Sent, received: Received | { error: unknown }) {
        this.method = sent.method;
        this.address = maskAddress(sent.url);
        this.elapsed = sent.elapsed;
        this.#sentAt = new Date(Date.now() - sent.elapsed).toISOString().slice(0, 19).replace("T", " ");
        this.#parts = sent.parts;
        this.#sent = describe(sent.headers, sent.body);
        if ("error" in received) {
            this.status = undefined;
            this.outcome = `no response (${describeError(received.error)})`;
        } else {
            this.status = received.status;
            this.outcome = `${received.status} ${received.reason}`.trimEnd();
            this.#received = describe(received.headers, received.body);
        }
    }

    /** Writes a curl command that sends the same request. Replace the masked values before you run it. */
    toCurl(): string {
        const { headers, body, isCut } = this.#sent;
        const isUpload = this.#parts.length > 0;
        let command = "curl";
        // curl chooses GET by itself, and POST for a body.
        if (this.method !== (body !== undefined || isUpload ? "POST" : "GET"))
            command += this.method === "HEAD" ? " --head" : ` -X ${this.method}`;
        const lines = [`${command} ${quote(this.address)}`];
        for (const [name, value] of headers)
            // curl writes these itself, and a boundary of its own for a form.
            if (!/^content-length$/i.test(name) && !(isUpload && /^content-type$/i.test(name)))
                lines.push(`-H ${quote(`${name}: ${value}`)}`);
        lines.push(...this.#parts.map((part) => `-F ${quote(part)}`));
        if (body !== undefined) lines.push(`--data-raw ${quote(body)}`);
        return lines.join(" \\\n  ") + (isCut ? "\n# The body is longer than this and was cut." : "");
    }

    /**
     * Writes a bug report in Markdown that can be pasted into a work item without editing.
     *
     * `expected` is what should have happened, such as `201 Created`. By default, a successful status.
     */
    toBugReport(expected?: string): string {
        const outcome = this.outcome.split(/[\r\n]+/).join(" ");
        return [
            `# ${this.method} ${this.address}: ${outcome}`,
            "## Steps to reproduce",
            "Send this request:",
            block("shell", this.toCurl()),
            "## Expected result",
            expected || "A successful status (2xx).",
            "## Actual result",
            outcome,
            block("text", this.toString()),
            `- **Sent:** ${this.#sentAt} UTC`,
        ].join("\n\n");
    }

    /** Writes the request and the response. Each body is limited to 4096 characters. */
    toString(): string {
        const lines = [`> ${this.method} ${this.address}`, ...write(">", this.#sent)];
        lines.push(...this.#parts.map((part) => `> ${part}`));
        lines.push("", `< ${this.outcome}, after ${Math.round(this.elapsed)} ms`);
        if (this.#received) lines.push(...write("<", this.#received));
        return lines.join("\n");
    }

    /** @internal */
    [inspect.custom](): string {
        return `<${this.method} ${this.address}: ${this.outcome}>`;
    }
}

const recorder = new AsyncLocalStorage<(exchange: Exchange) => void>();

/**
 * Lists every request that is sent inside `run`, also one without a response, and returns what `run` returns.
 *
 * Tests that run at the same time don't see each other's requests. `onExchange` is called for each one too. A
 * recording inside another one takes its place until it ends.
 */
export function record<T>(
    run: (exchanges: readonly Exchange[]) => T,
    onExchange?: (exchange: Exchange) => void,
): T {
    const exchanges: Exchange[] = [];
    return recorder.run(
        (exchange) => {
            exchanges.push(exchange);
            onExchange?.(exchange);
        },
        () => run(exchanges),
    );
}

const listeners = new Set<(item: Exchange) => void>();

/**
 * Calls `onExchange` for every request of the process, until you call the function that it returns.
 *
 * This is for the setup of a test runner, whose hooks can't put a function around a test. It doesn't see what is
 * inside `record`.
 */
export function recordAll(onExchange: (item: Exchange) => void): () => void {
    const listener = (item: Exchange) => onExchange(item);
    listeners.add(listener);
    return () => void listeners.delete(listener);
}

export function currentRecorder(): ((item: Exchange) => void) | undefined {
    const own = recorder.getStore();
    if (own || !listeners.size) return own;
    return (item) => {
        for (const listener of listeners) listener(item);
    };
}

/** Writes a field of an upload as curl does. */
export function describeField(name: string, value: string): string {
    return `${name}=${isSensitiveField(name) ? MASK : value}`;
}

export function describeError(error: unknown): string {
    if (!(error instanceof Error)) return String(error);
    // A host with several addresses gives one error for each, and none of its own.
    const { code } = error as NodeJS.ErrnoException;
    return `${error.name}: ${error.message || code || "unknown"}`;
}

/** Reads the type and the charset from the headers. */
export function mediaType(headers: Pairs): { type: string | undefined; charset: string | undefined } {
    const value = headers.find(([name]) => name.toLowerCase() === "content-type")?.[1];
    const charset = value && /;\s*charset\s*=\s*"?([^\s;"]+)/i.exec(value)?.[1];
    return { type: value?.split(";")[0]?.trim().toLowerCase() || undefined, charset: charset || undefined };
}

/** Reads a body as text. UTF-8 when the server names no charset, or one that does not exist. */
export function decode(body: Uint8Array, charset: string | undefined): string {
    try {
        return new TextDecoder(charset).decode(body);
    } catch {
        return new TextDecoder().decode(body);
    }
}

interface Described {
    headers: Pairs;
    body: string | undefined;
    isCut: boolean;
}

function describe(headers: Pairs, body: Uint8Array | undefined): Described {
    const masked = headers.map(([name, value]) => [name, maskHeader(name, value)] as const);
    if (!body?.length) return { headers: masked, body: undefined, isCut: false };
    const { type, charset } = mediaType(headers);
    if (type && !TEXT_TYPE.test(type))
        return { headers: masked, body: `(${body.length} bytes of ${type})`, isCut: false };
    const text = decode(body, charset);
    if (text.length <= MAX_BODY_LENGTH) return { headers: masked, body: maskBody(text), isCut: false };
    const start = maskBody(text.slice(0, MAX_BODY_LENGTH).toWellFormed());
    return { headers: masked, body: `${start}... (${text.length} characters in total)`, isCut: true };
}

function write(mark: string, { headers, body }: Described): string[] {
    const lines = headers.map(([name, value]) => `${mark} ${name}: ${value}`);
    return body ? [...lines, "", body] : lines;
}

function quote(value: string): string {
    return `'${value.replaceAll("'", "'\\''")}'`;
}

function block(language: string, content: string): string {
    // A fence has to be longer than any row of backticks in its content.
    let fence = "```";
    while (content.includes(fence)) fence += "`";
    return `${fence}${language}\n${content}\n${fence}`;
}

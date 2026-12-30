import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { Client, type Request, type RequestOptions } from "../src/index.ts";

/** Runs the cases of the spec folder, which the Fetchly of every language must pass. */
function read(name: string): any[] {
    return JSON.parse(readFileSync(new URL(`../../spec/${name}.json`, import.meta.url), "utf8"));
}

for (const item of read("addresses"))
    test(`address: ${item.name}`, async () => {
        const query: Record<string, (string | null)[]> = {};
        for (const [name, value] of item.query ?? []) (query[name] ??= []).push(value);
        const sent: string[] = [];
        const client = new Client(item.base, {
            transport: (request) => {
                sent.push(request.url);
                return { status: 200 };
            },
        });
        const call = client.get(item.route, { path: item.path, query });
        if (item.error) await assert.rejects(call, TypeError);
        else await call;
        assert.deepEqual(sent, item.error ? [] : [item.address]);
    });

for (const item of read("bodies"))
    test(`body: ${item.name}`, async () => {
        const sent: Request[] = [];
        const client = new Client("https://shop.test", {
            transport: (request) => {
                sent.push(request);
                return { status: 200 };
            },
        });
        const options: RequestOptions = { headers: item.headers, body: item.body, form: item.form };
        if (item.file) options.files = { file: new File(["a"], "a.txt") };
        const call = client.post("x", options);
        if (item.error) {
            await assert.rejects(call, TypeError);
            assert.deepEqual(sent, []);
            return;
        }
        assert.equal((await call).sentBody, item.sent);
        const types = sent[0]?.headers.filter(([name]) => name.toLowerCase() === "content-type");
        assert.deepEqual(
            types?.map(([, value]) => value),
            item.contentType ? [item.contentType] : [],
        );
    });

for (const item of read("data"))
    test(`data: ${item.status} ${item.type} '${item.body}'`, async () => {
        const reply = { status: item.status, body: item.body, headers: { "Content-Type": item.type } };
        const response = await new Client("https://shop.test", { transport: () => reply }).get();
        assert.deepEqual(response.data(), item.hasData ? [1] : undefined);
    });

for (const item of read("reports"))
    test(`report: ${item.name}`, async () => {
        const { request, response: answer = { status: 200 } } = item;
        const headers: Record<string, string> = { ...answer.headers };
        if (answer.type) {
            headers["Content-Type"] = answer.type;
            headers["Content-Length"] = String(Buffer.byteLength(answer.body));
        }
        const { file } = request;
        const options: RequestOptions = { headers: request.headers, body: request.body, form: request.form };
        if (file) options.files = { [file.field]: new File(["x"], file.name, { type: file.type }) };
        const client = new Client(undefined, { transport: () => ({ ...answer, headers }) });
        const response = await client.request(request.method, request.address, options);

        if (item.curl) assert.equal(response.toCurl(), item.curl);
        if (item.report) {
            const report = response
                .toBugReport(item.expected)
                .replace(/after \d+ ms/g, "after {time} ms")
                .replace(/\d{4}-\d\d-\d\d \d\d:\d\d:\d\d UTC/g, "{date} UTC");
            assert.deepEqual(report.split("\n"), item.report);
        }
    });

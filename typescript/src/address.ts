/** Builds the address of a request. The rules are the same in every language, see spec/. */

export type Value = string | number | bigint | boolean | null | undefined;
export type Values = Readonly<Record<string, Value | readonly Value[]>>;

const HTTP = /^https?:\/\//i;
// "items:search" is a path, but "localhost:5000" and "ftp://host" are addresses of their own.
const OTHER_ADDRESS = /^[a-z][a-z0-9+.-]*:(\/\/|[0-9])/i;

/** Lists every name with its value. A name with several values is there once for each. */
export function toPairs(values: Values | undefined): [string, string][] {
    return Object.entries(values ?? {}).flatMap(([name, value]) =>
        (Array.isArray(value) ? value : [value]).map((item): [string, string] => [name, String(item ?? "")]),
    );
}

/** Joins the parts to one absolute address. */
export function buildAddress(
    base: string | undefined,
    route: string,
    path: Readonly<Record<string, string | number | bigint>> | undefined,
    query: Values | undefined,
): string {
    route = fillIn(route, path ?? {});
    let address;
    if (HTTP.test(route)) address = route;
    else if (!base)
        throw new TypeError(
            "The address must start with http:// or https://, because the client has no base URL.",
        );
    else if (!HTTP.test(base)) throw new TypeError("The base URL must start with http:// or https://.");
    else if (OTHER_ADDRESS.test(route.replace(/^\/+/, "")))
        throw new TypeError("The route looks like an address of its own. Start it with http:// or https://.");
    else if (route)
        address = `${base.replace(/[?#][^]*$/, "").replace(/\/+$/, "")}/${route.replace(/^\/+/, "")}`;
    else address = base;

    const url = parse(address);
    const more = toPairs(query).map(([name, value]) => `${escape(name)}=${escape(value)}`);
    if (more.length) url.search = [url.search.replace(/^\?|&$/g, ""), ...more].filter(Boolean).join("&");
    return url.href;
}

/** Reads an address. The message of the error never has the address in it, because it can hold a secret. */
export function parse(address: string, base?: string): URL {
    const url = URL.canParse(address, base) ? new URL(address, base) : undefined;
    if (!url || /^https?:\/\/(?:[/?#]|$)/i.test(address)) throw new TypeError("The address is not valid.");
    return url;
}

function fillIn(route: string, path: Readonly<Record<string, string | number | bigint>>): string {
    for (const [name, value] of Object.entries(path)) {
        const placeholder = `{${name}}`;
        if (!route.includes(placeholder))
            throw new TypeError(`The route does not contain the path parameter '${placeholder}'.`);
        const text = String(value ?? "");
        // An address treats these as navigation, also when escaped, and would silently change the target.
        if (["", ".", ".."].includes(text))
            throw new TypeError(`The path parameter '${name}' cannot be empty, '.' or '..'.`);
        // Escaped values cannot contain braces, so a value is never mistaken for a later placeholder.
        route = route.replaceAll(placeholder, () => escape(text));
    }
    return route;
}

/** Escapes a value as .NET and Python do. JavaScript leaves some characters out. */
export function escape(value: string): string {
    return encodeURIComponent(value.toWellFormed()).replace(
        /[!'()*]/g,
        (character) => `%${character.charCodeAt(0).toString(16).toUpperCase()}`,
    );
}

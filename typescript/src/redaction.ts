/** Masks values whose name looks sensitive. The rules are the same in every language, see spec/. */

export const MASK = "[REDACTED]";

const SENSITIVE_NAME =
    /auth|cookie|token|secret|password|passwd|pwd|key|signature|credential|session|jwt|^(sig|code|sid)$/i;
// Bodies have fields such as "author" and "code" that a report needs, so fewer names count there.
const SENSITIVE_FIELD =
    /token|secret|password|passwd|pwd|credential|api[_-]?key|private[_-]?key|authorization|cookie|^(jwt|pw|session[_-]?id|cvv|cvc)$/i;
const QUERY_PAIR = /(?<=[?&])([^=&]*)=[^&]*/g;
// The end of a value can be missing, because a long body is cut before it is masked.
// A list or an object is masked as a whole.
const JSON_PROPERTY = /"([^"\\]*)"(\s*:\s*)(?:"(?:[^"\\]|\\[^])*(?:"|\\?$)|-?[0-9][0-9.eE+-]*|([[{]))/g;
const FORM_PAIR = /(?<=^|&)([^=&\s{}<>"]+)=[^&\s]*/g;
const TEXT_OR_BRACKET = /"(?:[^"\\]|\\[^])*(?:"|\\?$)|[[\]{}]/g;

/** Whether the value of a header or a query parameter with this name is masked. */
export function isSensitive(name: string): boolean {
    return SENSITIVE_NAME.test(name);
}

/** Whether the value of a JSON property or a form field with this name is masked. */
export function isSensitiveField(name: string): boolean {
    return SENSITIVE_FIELD.test(name);
}

/** Masks query values, and leaves out user information and the fragment, which can carry credentials. */
export function maskAddress(address: string): string {
    return normalizeUnreserved(address)
        .replace(/#[^]*$/, "")
        .replace(/^([a-z][a-z0-9+.-]*:)?\/\/[^/?]*@/i, "$1//")
        .replace(QUERY_PAIR, (pair, name) => (isSensitive(decode(name)) ? `${name}=${MASK}` : pair));
}

function normalizeUnreserved(address: string): string {
    return address.replace(/%([0-9a-f]{2})/gi, (escape, hex: string) => {
        const character = String.fromCharCode(Number.parseInt(hex, 16));
        return /[a-z0-9._~-]/i.test(character) ? character : escape;
    });
}

/** Masks the value of a header by the name of the header. */
export function maskHeader(name: string, value: string): string {
    if (isSensitive(name)) return MASK;
    return /^(location|referer)$/i.test(name) ? maskAddress(value) : value;
}

/** Masks JSON properties and form fields by name. */
export function maskBody(body: string): string {
    return maskJson(body).replace(FORM_PAIR, (pair, name) =>
        isSensitiveField(decode(name)) ? `${name}=${MASK}` : pair,
    );
}

function maskJson(body: string): string {
    const parts: string[] = [];
    let position = 0;
    for (const match of body.matchAll(JSON_PROPERTY)) {
        const [all, name = "", colon = "", bracket] = match;
        if (match.index < position || !isSensitiveField(name)) continue;
        parts.push(body.slice(position, match.index), `"${name}"${colon}"${MASK}"`);
        const end = match.index + all.length;
        position = bracket ? endOfNested(body, end - 1) : end;
    }
    return parts.join("") + body.slice(position);
}

/** Finds the bracket that closes the one at the start, or the end of the body when it was cut. */
function endOfNested(body: string, start: number): number {
    const brackets = new RegExp(TEXT_OR_BRACKET);
    brackets.lastIndex = start;
    let depth = 0;
    for (let match = brackets.exec(body); match; match = brackets.exec(body)) {
        if (match[0] === "[" || match[0] === "{") depth++;
        else if ((match[0] === "]" || match[0] === "}") && --depth === 0) return brackets.lastIndex;
    }
    return body.length;
}

function decode(name: string): string {
    // One part that is not valid must not hide the rest of a name.
    return name.replace(/(?:%[0-9a-f]{2})+/gi, (part) =>
        Buffer.from(part.replaceAll("%", ""), "hex").toString(),
    );
}

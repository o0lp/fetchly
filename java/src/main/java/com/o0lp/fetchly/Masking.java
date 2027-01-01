package com.o0lp.fetchly;

import java.io.ByteArrayOutputStream;
import java.nio.charset.StandardCharsets;
import java.util.function.Predicate;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Masks values whose name looks sensitive. The rules are the same in every language, see spec/. */
final class Masking {
    static final String MASK = "[REDACTED]";

    private static final Pattern SENSITIVE_NAME = Pattern.compile("(?i)auth|cookie|token|secret|password|passwd|pwd"
            + "|key|signature|credential|session|jwt|^(sig|code|sid)\\z");
    // Bodies have fields such as "author" and "code" that a report needs, so fewer names count there.
    private static final Pattern SENSITIVE_FIELD = Pattern.compile("(?i)token|secret|password|passwd|pwd|credential"
            + "|api[_-]?key|private[_-]?key|authorization|cookie|^(jwt|pw|session[_-]?id|cvv|cvc)\\z");
    private static final Pattern QUERY_PAIR = Pattern.compile("(?<=[?&])([^=&]*+)=[^&]*");
    private static final Pattern UNRESERVED_ESCAPE = Pattern.compile("%([0-9a-f]{2})", Pattern.CASE_INSENSITIVE);
    // The end of a value can be missing, because a long body is cut before it is masked. The possessive repeats (*+)
    // keep Java from running out of stack in a long text.
    private static final String TEXT = "\"(?:[^\"\\\\]|\\\\.)*+(?:\"|\\\\?\\z)";
    // A list or an object is masked as a whole.
    private static final Pattern JSON_PROPERTY = Pattern.compile(
            "\"([^\"\\\\]*+)\"(\\s*+:\\s*+)(?:" + TEXT + "|-?[0-9][0-9.eE+-]*+|([\\[{]))", Pattern.DOTALL);
    private static final Pattern FORM_PAIR = Pattern.compile("(?:^|(?<=&))([^=&\\s{}<>\"]++)=[^&\\s]*+");
    private static final Pattern TEXT_OR_BRACKET = Pattern.compile(TEXT + "|[\\[\\]{}]", Pattern.DOTALL);
    private static final Pattern ESCAPED = Pattern.compile("(?i)(?:%[0-9a-f]{2})++");

    private Masking() {}

    /** Whether the value of a header or a query parameter with this name is masked. */
    static boolean isSensitive(String name) {
        return SENSITIVE_NAME.matcher(name).find();
    }

    /** Whether the value of a JSON property or a form field with this name is masked. */
    static boolean isSensitiveField(String name) {
        return SENSITIVE_FIELD.matcher(name).find();
    }

    /** Masks query values, and leaves out user information and the fragment, which can carry credentials. */
    static String maskAddress(String address) {
        var plain = address.replaceFirst("(?s)#.*", "").replaceFirst("(?i)^([a-z][a-z0-9+.-]*:)?//[^/?]*@", "$1//");
        plain = normalizeUnreserved(plain);
        return replace(QUERY_PAIR, plain, pair -> isSensitive(decode(pair.group(1))));
    }

    /** Masks the value of a header by the name of the header. */
    static String maskHeader(String name, String value) {
        if (isSensitive(name)) return MASK;
        return name.equalsIgnoreCase("location") || name.equalsIgnoreCase("referer") ? maskAddress(value) : value;
    }

    /** Masks JSON properties and form fields by name. */
    static String maskBody(String body) {
        return replace(FORM_PAIR, maskJson(body), pair -> isSensitiveField(decode(pair.group(1))));
    }

    private static String replace(Pattern pattern, String text, Predicate<Matcher> isSecret) {
        var matcher = pattern.matcher(text);
        var result = new StringBuilder();
        while (matcher.find()) {
            var pair = isSecret.test(matcher) ? matcher.group(1) + "=" + MASK : matcher.group();
            matcher.appendReplacement(result, Matcher.quoteReplacement(pair));
        }
        return matcher.appendTail(result).toString();
    }

    private static String maskJson(String body) {
        var result = new StringBuilder();
        var position = 0;
        var match = JSON_PROPERTY.matcher(body);
        while (match.find()) {
            if (match.start() < position || !isSensitiveField(match.group(1))) continue;
            result.append(body, position, match.start());
            result.append('"').append(match.group(1)).append('"').append(match.group(2));
            result.append('"').append(MASK).append('"');
            position = match.group(3) == null ? match.end() : endOfNested(body, match.end() - 1);
        }
        return result.append(body, position, body.length()).toString();
    }

    /** Finds the bracket that closes the one at the start, or the end of the body when it was cut. */
    private static int endOfNested(String body, int start) {
        var bracket = TEXT_OR_BRACKET.matcher(body);
        var depth = 0;
        for (var found = bracket.find(start); found; found = bracket.find()) {
            var text = bracket.group();
            if (text.equals("[") || text.equals("{")) depth++;
            else if ((text.equals("]") || text.equals("}")) && --depth == 0) return bracket.end();
        }
        return body.length();
    }

    /** One part that is not valid must not hide the rest of a name. */
    private static String decode(String name) {
        return ESCAPED.matcher(name).replaceAll(part -> {
            var bytes = new ByteArrayOutputStream();
            for (var code : part.group().substring(1).split("%")) bytes.write(Integer.parseInt(code, 16));
            return Matcher.quoteReplacement(bytes.toString(StandardCharsets.UTF_8));
        });
    }

    private static String normalizeUnreserved(String address) {
        return UNRESERVED_ESCAPE.matcher(address).replaceAll(match -> {
            var value = (char) Integer.parseInt(match.group(1), 16);
            return Character.isLetterOrDigit(value) && value < 128 || "-._~".indexOf(value) >= 0
                    ? String.valueOf(value)
                    : match.group();
        });
    }
}

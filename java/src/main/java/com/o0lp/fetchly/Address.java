package com.o0lp.fetchly;

import java.net.IDN;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Optional;
import java.util.regex.Pattern;

/** Builds the address of a request. The rules are the same in every language, see spec/. */
final class Address {
    private static final Pattern HTTP = Pattern.compile("(?i)^https?://");
    // "items:search" is a path, but "localhost:5000" and "ftp://host" are addresses of their own.
    private static final Pattern OTHER_ADDRESS = Pattern.compile("(?i)^[a-z][a-z0-9+.-]*:(//|[0-9])");
    private static final Pattern PARTS = Pattern.compile(
            "(?is)(https?)://(?:([^/?#\\\\]*)@)?([^/?#\\\\@]*?)(?::([0-9]*))?([/\\\\][^?#]*)?(\\?[^#]*)?(#.*)?");
    private static final Pattern HOST = Pattern.compile("[0-9a-z._-]+|\\[[0-9a-f:.]+]");

    private Address() {}

    /** Joins the parts to one absolute address. */
    static String build(String base, String route, Map<String, String> path, List<Header> query) {
        route = fillIn(route, path);
        String address;
        if (HTTP.matcher(route).find()) address = route;
        else if (base == null || base.isEmpty())
            throw new IllegalArgumentException(
                    "The address must start with http:// or https://, because the client has no base URL.");
        else if (!HTTP.matcher(base).find())
            throw new IllegalArgumentException("The base URL must start with http:// or https://.");
        else if (OTHER_ADDRESS.matcher(route.replaceFirst("^/+", "")).find())
            throw new IllegalArgumentException(
                    "The route looks like an address of its own. Start it with http:// or https://.");
        else if (route.isEmpty()) address = base;
        else
            address = base.replaceFirst("(?s)[?#].*", "").replaceFirst("/+$", "") + "/" + route.replaceFirst("^/+", "");

        if (!query.isEmpty()) {
            var hash = address.indexOf('#');
            var fragment = hash < 0 ? "" : address.substring(hash);
            var start = hash < 0 ? address : address.substring(0, hash);
            start = start.contains("?") ? start.replaceFirst("[?&]$", "") : start;
            address = start + (start.contains("?") ? "&" : "?") + pairs(query) + fragment;
        }
        return parse(address);
    }

    /** Cleans an address. The message of the error never has the address in it, because it can hold a secret. */
    static String parse(String address) {
        var parts = PARTS.matcher(address);
        if (!parts.matches()) throw notValid();
        var scheme = parts.group(1).toLowerCase(Locale.ROOT);
        try {
            var name = parts.group(3);
            var host = (name.startsWith("[") ? name : IDN.toASCII(name)).toLowerCase(Locale.ROOT);
            if (!HOST.matcher(host).matches()) throw notValid();
            var port = parts.group(4);
            if (port == null || port.isEmpty() || Integer.parseInt(port) == (scheme.equals("https") ? 443 : 80))
                port = "";
            else if (Integer.parseInt(port) > 65535) throw notValid();
            else port = ":" + port;
            var user = parts.group(2) == null ? "" : clean(parts.group(2), "@") + "@";
            var path =
                    resolveDots(Optional.ofNullable(parts.group(5)).orElse("/").replace('\\', '/'));
            var query = Optional.ofNullable(parts.group(6)).orElse("");
            var fragment = Optional.ofNullable(parts.group(7)).orElse("");
            if (!fragment.isEmpty()) fragment = "#" + clean(fragment.substring(1), "#");
            var result = scheme + "://" + user + host + port + clean(path, "[]") + clean(query, "") + fragment;
            return URI.create(result).toString();
        } catch (IllegalArgumentException error) {
            throw notValid();
        }
    }

    /** Reads the target of a redirect. Empty when it isn't HTTP. */
    static Optional<String> resolve(String base, String location) {
        if (HTTP.matcher(location).find()) return Optional.of(parse(location));
        if (location.matches("(?is)[a-z][a-z0-9+.-]*:.*")) return Optional.empty();
        var start = origin(base);
        var path = base.substring(start.length()).replaceFirst("(?s)[?#].*", "");
        if (location.startsWith("//")) start = start.replaceFirst("//.*", "");
        else if (location.startsWith("?")) start += path;
        else if (location.isEmpty() || location.startsWith("#")) return Optional.of(base.replaceFirst("(?s)#.*", ""));
        else if (!location.startsWith("/")) start += path.substring(0, path.lastIndexOf('/') + 1);
        return Optional.of(parse(start + location));
    }

    /** The part before the path, without a user name. */
    static String origin(String address) {
        var parts = PARTS.matcher(address);
        if (!parts.matches()) throw notValid();
        return address.substring(0, parts.start(5));
    }

    static boolean isSameSite(String one, String other) {
        return withoutUser(origin(one)).equals(withoutUser(origin(other)));
    }

    /** A user name in an address is never sent. See {@link Client#basicAuth}. */
    static String withoutUser(String address) {
        return address.replaceFirst("//[^/?#]*@", "//");
    }

    private static IllegalArgumentException notValid() {
        // The cause has the address in its message, so it is left out.
        return new IllegalArgumentException("The address is not valid.");
    }

    private static String fillIn(String route, Map<String, String> path) {
        for (var item : path.entrySet()) {
            var placeholder = "{" + item.getKey() + "}";
            if (!route.contains(placeholder))
                throw new IllegalArgumentException(
                        "The route does not contain the path parameter '%s'.".formatted(placeholder));
            // An address treats these as navigation, also when escaped, and would silently change the target.
            if (List.of("", ".", "..").contains(item.getValue()))
                throw new IllegalArgumentException(
                        "The path parameter '%s' cannot be empty, '.' or '..'.".formatted(item.getKey()));
            // Escaped values cannot contain braces, so a value is never mistaken for a later placeholder.
            route = route.replace(placeholder, escape(item.getValue()));
        }
        return route;
    }

    static String pairs(List<Header> values) {
        var texts = new ArrayList<String>();
        for (var item : values) texts.add(escape(item.name()) + "=" + escape(item.value()));
        return String.join("&", texts);
    }

    private static String resolveDots(String path) {
        var segments = path.substring(1).split("/", -1);
        var kept = new ArrayList<String>();
        for (var index = 0; index < segments.length; index++) {
            var plain = segments[index].replaceAll("(?i)%2e", ".");
            var isDots = plain.equals(".") || plain.equals("..");
            if (plain.equals("..") && !kept.isEmpty()) kept.remove(kept.size() - 1);
            if (!isDots) kept.add(segments[index]);
            else if (index == segments.length - 1) kept.add("");
        }
        return "/" + String.join("/", kept);
    }

    /** Escapes everything that has a meaning in an address. */
    static String escape(String value) {
        return encode(value, "-._~", false);
    }

    /** Escapes only what an address can't have, and leaves what is escaped already. */
    private static String clean(String text, String alsoEscape) {
        var allowed = "-._~:/?#[]@!$&'()*+,;=";
        for (var character : alsoEscape.split("")) allowed = allowed.replace(character, "");
        return encode(text, allowed, true);
    }

    private static String encode(String text, String allowed, boolean keepEscapes) {
        var result = new StringBuilder();
        var bytes = text.getBytes(StandardCharsets.UTF_8);
        for (var index = 0; index < bytes.length; index++) {
            var character = (char) (bytes[index] & 0xff);
            var isPlain = character < 128 && Character.isLetterOrDigit(character) || allowed.indexOf(character) >= 0;
            var isEscape = keepEscapes
                    && character == '%'
                    && index + 2 < bytes.length
                    && Character.digit(bytes[index + 1], 16) >= 0
                    && Character.digit(bytes[index + 2], 16) >= 0;
            if (isPlain || isEscape) result.append(character);
            else result.append("%%%02X".formatted((int) character));
        }
        return result.toString();
    }
}

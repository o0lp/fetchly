package com.o0lp.fetchly;

import java.net.ProxySelector;
import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import javax.net.ssl.SSLContext;

/** The settings of a {@link Client}. All of them are optional. */
public final class ClientOptions {
    final List<Header> headers = new ArrayList<>();
    Duration timeout = Duration.ofSeconds(100);
    boolean followRedirects = true;
    SSLContext tls;
    ProxySelector proxy;
    JsonCodec json;
    Transport transport;

    ClientOptions() {}

    /**
     * Sends a header with every request. A header of a request takes the place of the same one here.
     *
     * @param name such as {@code Authorization}
     * @param value the value, see {@link Client#basicAuth}
     * @return these options
     */
    public ClientOptions header(String name, String value) {
        headers.add(new Header(name, value));
        return this;
    }

    /**
     * Sets the time for a whole request, with redirects and the body.
     *
     * @param timeout the time, 100 seconds by default, or {@link Client#NO_LIMIT}
     * @return these options
     */
    public ClientOptions timeout(Duration timeout) {
        this.timeout = checkTimeout(timeout);
        return this;
    }

    /**
     * Sets whether a redirect is followed.
     *
     * @param followRedirects false to check the redirect itself
     * @return these options
     */
    public ClientOptions followRedirects(boolean followRedirects) {
        this.followRedirects = followRedirects;
        return this;
    }

    /**
     * Sets which certificates to trust and to show, for a server with one of its own.
     *
     * @param tls the context
     * @return these options
     */
    public ClientOptions tls(SSLContext tls) {
        this.tls = tls;
        return this;
    }

    /**
     * Sets the proxy. By default, it is the one in the system properties of Java, such as {@code https.proxyHost}.
     *
     * @param proxy the proxy
     * @return these options
     */
    public ClientOptions proxy(ProxySelector proxy) {
        this.proxy = proxy;
        return this;
    }

    /**
     * Sets how JSON is written and read.
     *
     * @param json the codec. By default, Fetchly finds Jackson or Gson.
     * @return these options
     */
    public ClientOptions json(JsonCodec json) {
        this.json = json;
        return this;
    }

    /**
     * Answers the requests without a network, in a unit test.
     *
     * @param transport gives the answers
     * @return these options
     */
    public ClientOptions transport(Transport transport) {
        this.transport = transport;
        return this;
    }

    static Duration checkTimeout(Duration timeout) {
        if (timeout.isZero() || timeout.isNegative())
            throw new IllegalArgumentException("A timeout must be more than 0. Client.NO_LIMIT is no limit.");
        return timeout;
    }
}

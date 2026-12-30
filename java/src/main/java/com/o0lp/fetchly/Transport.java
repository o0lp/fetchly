package com.o0lp.fetchly;

import java.io.IOException;

/**
 * Sends a request and waits for the answer. Give the client one of your own to test without a network.
 *
 * <pre>{@code
 * var api = new Client("https://shop.test", it -> it.transport(request -> Reply.of(200, "{}")));
 * }</pre>
 */
@FunctionalInterface
public interface Transport {
    /**
     * Sends a request.
     *
     * @param request what to send, and how long it may take
     * @return the answer
     * @throws IOException when no response arrives
     * @throws InterruptedException when the thread is interrupted
     */
    Reply send(Request request) throws IOException, InterruptedException;
}

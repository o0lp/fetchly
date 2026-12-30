package com.o0lp.fetchly;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.function.Consumer;

/**
 * Lists every request of a test, also one that got no response.
 *
 * <pre>{@code
 * try (var recorder = ExchangeRecorder.start()) {
 *     runTheCheckout();
 *     System.out.println(recorder.exchanges());
 * }
 * }</pre>
 *
 * <p>It sees the requests of its own thread and of the threads that this one starts later, so tests that run at the same
 * time don't see each other's requests. A thread of a pool that existed before isn't seen. A recording inside another one
 * takes its place until it ends.
 */
public final class ExchangeRecorder implements AutoCloseable {
    private static final InheritableThreadLocal<ExchangeRecorder> CURRENT = new InheritableThreadLocal<>();
    private static final List<Consumer<? super Exchange>> LISTENERS = new CopyOnWriteArrayList<>();

    private final ExchangeRecorder outer = CURRENT.get();
    private final List<Exchange> exchanges = new ArrayList<>();
    private final Consumer<? super Exchange> onExchange;
    private volatile boolean closed;

    private ExchangeRecorder(Consumer<? super Exchange> onExchange) {
        this.onExchange = onExchange;
    }

    /**
     * Starts to record.
     *
     * @return the recorder, to close at the end of the test
     */
    public static ExchangeRecorder start() {
        return start(exchange -> {});
    }

    /**
     * Starts to record, and calls a function for each request when it ends.
     *
     * @param onExchange gets each request with its response
     * @return the recorder, to close at the end of the test
     */
    public static ExchangeRecorder start(Consumer<? super Exchange> onExchange) {
        var recorder = new ExchangeRecorder(onExchange);
        CURRENT.set(recorder);
        return recorder;
    }

    /**
     * Calls a function for every request of the process, for the setup of a test framework. It doesn't see the ones that
     * a recorder of a test gets.
     *
     * @param onExchange gets each request
     * @return stops it
     */
    public static Runnable recordAll(Consumer<? super Exchange> onExchange) {
        LISTENERS.add(onExchange);
        return () -> LISTENERS.remove(onExchange);
    }

    static void record(Exchange exchange) {
        var recorder = CURRENT.get();
        // A thread of the test can outlive its recording.
        if (recorder == null || recorder.closed) {
            LISTENERS.forEach(it -> it.accept(exchange));
            return;
        }
        synchronized (recorder.exchanges) {
            recorder.exchanges.add(exchange);
        }
        recorder.onExchange.accept(exchange);
    }

    /**
     * The requests so far, in the order in which they ended.
     *
     * @return a copy of the list
     */
    public List<Exchange> exchanges() {
        synchronized (exchanges) {
            return List.copyOf(exchanges);
        }
    }

    /** Ends the recording. Close it in the thread that started it. */
    @Override
    public void close() {
        closed = true;
        if (CURRENT.get() != this) return;
        if (outer == null) CURRENT.remove();
        else CURRENT.set(outer);
    }
}

package com.o0lp.fetchly;

import java.lang.reflect.Type;

/**
 * Writes and reads JSON with the library of your choice.
 *
 * <p>Fetchly finds Jackson 3, Jackson 2 or Gson by itself, in this order. Give the client one of these for another
 * library, or for settings of your own.
 */
public interface JsonCodec {
    /**
     * Writes a value as JSON.
     *
     * @param value the value
     * @return the text
     */
    String write(Object value);

    /**
     * Reads a value from JSON.
     *
     * @param json the text
     * @param type what to read it as
     * @return the value
     */
    Object read(String json, Type type);
}

package com.o0lp.fetchly;

/**
 * A name with its value.
 *
 * @param name such as {@code Content-Type}
 * @param value the value, which can be a secret
 */
public record Header(String name, String value) {
    /** Writes it with a sensitive value masked. */
    @Override
    public String toString() {
        return name + ": " + Masking.maskHeader(name, value);
    }
}

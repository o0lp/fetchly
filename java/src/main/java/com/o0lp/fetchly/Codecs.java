package com.o0lp.fetchly;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.SerializationFeature;
import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import java.io.UncheckedIOException;
import java.lang.reflect.Type;
import java.util.function.Supplier;
import tools.jackson.databind.json.JsonMapper;

/** The JSON libraries that Fetchly knows. Each class loads only when its library is there. */
final class Codecs {
    private Codecs() {}

    /** Found at the first use, so that a project without JSON needs no library. */
    static final class Found {
        static final JsonCodec CODEC = find();

        private Found() {}
    }

    private static JsonCodec find() {
        if (has("tools.jackson.databind.json.JsonMapper")) return new Jackson3();
        if (has("com.fasterxml.jackson.databind.ObjectMapper")) return new Jackson2();
        if (has("com.google.gson.Gson")) return new WithGson();
        return new Missing();
    }

    private static boolean has(String name) {
        try {
            Class.forName(name, false, Codecs.class.getClassLoader());
            return true;
        } catch (ClassNotFoundException error) {
            return false;
        }
    }

    static final class Jackson3 implements JsonCodec {
        private final JsonMapper mapper =
                JsonMapper.builder().findAndAddModules().build();

        @Override
        public String write(Object value) {
            return mapper.writeValueAsString(value);
        }

        @Override
        public Object read(String json, Type type) {
            return mapper.readValue(json, mapper.constructType(type));
        }
    }

    static final class Jackson2 implements JsonCodec {
        // As in Jackson 3 and Gson: a test can read only the fields that it needs, and a date is a text.
        private final ObjectMapper mapper = new ObjectMapper()
                .findAndRegisterModules()
                .disable(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES)
                .disable(SerializationFeature.WRITE_DATES_AS_TIMESTAMPS);

        @Override
        public String write(Object value) {
            try {
                return mapper.writeValueAsString(value);
            } catch (JsonProcessingException error) {
                throw new UncheckedIOException(error);
            }
        }

        @Override
        public Object read(String json, Type type) {
            try {
                return mapper.readValue(json, mapper.constructType(type));
            } catch (JsonProcessingException error) {
                throw new UncheckedIOException(error);
            }
        }
    }

    static final class WithGson implements JsonCodec {
        // Without this, Gson writes ' and < as codes, which makes a report hard to read.
        private final Gson gson = new GsonBuilder().disableHtmlEscaping().create();

        @Override
        public String write(Object value) {
            return gson.toJson(value);
        }

        @Override
        public Object read(String json, Type type) {
            return gson.fromJson(json, type);
        }
    }

    static final class Missing implements JsonCodec {
        private static final Supplier<IllegalStateException> ERROR = () -> new IllegalStateException(
                "Fetchly found no JSON library. Add Jackson or Gson to the project, or give the client a JsonCodec.");

        @Override
        public String write(Object value) {
            throw ERROR.get();
        }

        @Override
        public Object read(String json, Type type) {
            throw ERROR.get();
        }
    }
}

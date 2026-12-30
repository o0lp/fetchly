#!/bin/sh
# Uses the finished jar as another project would: without a JSON library, and with Gson.
set -eu
jar=$(realpath "$1")
gson=$(find "${MAVEN_REPO:-$HOME/.m2/repository}/com/google/code/gson/gson" -name 'gson-*.jar' | tail -1)
folder=$(mktemp -d)
cd "$folder"
cat > Use.java <<'JAVA'
import com.o0lp.fetchly.Client;
import com.o0lp.fetchly.ExchangeRecorder;
import com.o0lp.fetchly.Reply;
import com.o0lp.fetchly.StatusException;
import java.util.List;
import java.util.Map;

class Use {
    public static void main(String[] args) {
        var api = new Client("https://shop.test", it -> it.transport(request -> Reply.of(500, "{\"id\":7}")));
        try (var recorder = ExchangeRecorder.start()) {
            api.get("orders/{id}", it -> it.path("id", 7)).ensureSuccess();
            throw new IllegalStateException("No error, but " + recorder.exchanges());
        } catch (StatusException error) {
            if (!error.getMessage().contains("curl 'https://shop.test/orders/7'")) throw error;
        }
        String json;
        try {
            json = api.post("orders", it -> it.json(Map.of("ids", List.of(7)))).sentBody();
        } catch (IllegalStateException error) {
            json = error.getMessage();
        }
        if (!json.startsWith(args[0])) throw new IllegalStateException(json);
    }
}
JAVA
# A missing optional library is only a note for the compiler, so -Werror would be about the project and not about Fetchly.
javac -cp "$jar" Use.java
java -cp "$jar:." Use "Fetchly found no JSON library"
java -cp "$jar:$gson:." Use '{"ids":[7]}'
echo "The package works."

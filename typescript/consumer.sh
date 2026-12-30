#!/bin/sh
# Installs a packed package in a new project, and uses it from TypeScript, and from JavaScript with import and require.
set -eu
package=$(realpath "$1")
folder=$(mktemp -d)
cd "$folder"
npm init -y > /dev/null
npm install --no-audit --no-fund "$package" typescript@7 > /dev/null
cat > use.mts <<'TS'
import { Client, record } from "@o0lp/fetchly";
const shop = new Client("https://shop.test/api", { transport: () => ({ status: 201, body: '{"id":42}' }) });
const use = async () => {
  const reports: string[] = await record(async (exchanges) => {
    const order = (await shop.post("orders", { json: { item: "chair" } })).ensureSuccess().json<{ id: number }>();
    if (order.id !== 42) throw new Error("wrong order");
    return exchanges.map((exchange) => exchange.toBugReport());
  });
  if (!reports[0]?.startsWith("# POST https://shop.test/api/orders: 201 Created")) throw new Error("wrong report");
};
void use();
TS
npx tsc --strict --module nodenext --target es2024 --lib es2024,dom use.mts
cp use.mts use.cts
npx tsc --strict --module nodenext --target es2024 --lib es2024,dom use.cts
node use.mjs
node use.cjs
echo "The package works."

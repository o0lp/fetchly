#!/bin/sh
# Installs a packed package in a new project, and uses it from JavaScript and TypeScript.
set -eu
package=$(realpath "$1")
folder=$(mktemp -d)
cd "$folder"
npm init -y > /dev/null
npm pkg set type=module > /dev/null
npm install --no-audit --no-fund "$package" typescript@7 > /dev/null
cat > use.ts <<'TS'
import { Client, record } from "@o0lp/fetchly";
const shop = new Client("https://shop.test/api", { transport: () => ({ status: 201, body: '{"id":42}' }) });
const reports: string[] = await record(async (exchanges) => {
  const order = (await shop.post("orders", { json: { item: "chair" } })).ensureSuccess().json<{ id: number }>();
  if (order.id !== 42) throw new Error("wrong order");
  return exchanges.map((exchange) => exchange.toBugReport());
});
if (!reports[0]?.startsWith("# POST https://shop.test/api/orders: 201 Created")) throw new Error("wrong report");
TS
npx tsc --strict --module nodenext --target es2023 --lib es2023,dom use.ts
node use.js
echo "The package works."

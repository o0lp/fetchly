// The package is CommonJS, which works with import and with require, also in Jest.
import { execSync } from "node:child_process";
import { rmSync, writeFileSync } from "node:fs";

rmSync("dist", { recursive: true, force: true });
execSync("npx tsc -p tsconfig.build.json", { stdio: "inherit" });
writeFileSync("dist/package.json", '{ "type": "commonjs" }\n');

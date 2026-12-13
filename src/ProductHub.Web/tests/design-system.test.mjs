import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import path from "node:path";
import test from "node:test";

const sourceRoot = fileURLToPath(new URL("../src/", import.meta.url));
const source = readdirSync(sourceRoot, { recursive: true, withFileTypes: true })
  .filter((entry) => entry.isFile() && /\.(?:css|tsx)$/.test(entry.name))
  .map(({ parentPath, name }) => {
    const file = path.join(parentPath, name);
    return [path.relative(sourceRoot, file).split(path.sep).join("/"), readFileSync(file, "utf8")];
  });

test("frontend color comes from semantic roles", () => {
  const rawPalette = /\b(?:bg|text|border|ring|outline|accent|fill|stroke)-(?:slate|gray|zinc|neutral|stone|red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose)-\d{2,3}\b/;
  for (const [file, contents] of source) {
    if (file !== "shadcn.css") {
      assert.doesNotMatch(contents, /#[\da-f]{3,8}\b/i, `${file} must use a color role`);
    }
    assert.doesNotMatch(contents, rawPalette, `${file} must use a semantic utility or status tone`);
  }
});

test("feature tables use shared markup and primitives stay independent of features", () => {
  for (const [file, contents] of source.filter(([name]) => name.endsWith(".tsx"))) {
    if (file !== "components/ui/table.tsx") {
      assert.doesNotMatch(contents, /<(?:table|thead|tbody|tr|th|td)\b/, `${file} must use the shared table primitives`);
    }
    if (file.startsWith("components/ui/")) {
      assert.doesNotMatch(contents, /from\s+["']@\/(?:components\/(?!ui\/)|hooks\/)/, `${file} must not import feature components or hooks`);
    }
  }
});

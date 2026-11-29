import { format } from "./node_modules/prettier/index.mjs";

const languages = {
  JSON: { parser: "json", filepath: "document.json" },
  JS: { parser: "babel", filepath: "document.js" },
  JSX: { parser: "babel", filepath: "document.jsx" },
  TS: { parser: "typescript", filepath: "document.ts" },
  TSX: { parser: "typescript", filepath: "document.tsx" },
  CSS: { parser: "css", filepath: "document.css" },
  Markdown: { parser: "markdown", filepath: "document.md" },
};
for (const suffix of [
  "types.ts",
  "schema.ts",
  "styles.ts",
  "test.ts",
  "spec.ts",
  "config.ts",
  "d.ts",
]) {
  languages[suffix.toUpperCase()] = {
    parser: "typescript",
    filepath: `document.${suffix}`,
  };
}
try {
  const language = languages[process.argv[2]];
  if (!language)
    throw new Error("Tipo de texto não suportado pelo formatador.");
  let text = "";
  process.stdin.setEncoding("utf8");
  for await (const chunk of process.stdin) text += chunk;
  const indent = Number(process.argv[3]);
  if (!Number.isInteger(indent) || indent < 1 || indent > 16)
    throw new Error("Recuo deve estar entre 1 e 16 espaços.");
  process.stdout.write(
    await format(text, {
      ...language,
      tabWidth: indent,
      useTabs: false,
      endOfLine: text.includes("\r\n") ? "crlf" : "lf",
    }),
  );
} catch (error) {
  process.stderr.write(error instanceof Error ? error.message : String(error));
  process.exitCode = 1;
}

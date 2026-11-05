import { format } from "./node_modules/prettier/index.mjs";
const parsers = { JSON: "json", TSX: "typescript", CSS: "css" };
try {
  const parser = parsers[process.argv[2]];
  if (!parser) throw new Error("Tipo de texto não suportado.");
  let text = "";
  process.stdin.setEncoding("utf8");
  for await (const chunk of process.stdin) text += chunk;
  process.stdout.write(await format(text, {
    parser, tabWidth: Number(process.argv[3]) === 4 ? 4 : 2,
    useTabs: false, endOfLine: "crlf",
  }));
} catch (error) {
  process.stderr.write(error.message);
  process.exitCode = 1;
}

// Usage: node scripts/BuildIcons.cjs <directory containing lucide and sharp>
const fs = require("node:fs");
const path = require("node:path");
const modules = process.argv[2];
if (!modules) throw new Error("Provide the Node module directory containing lucide and sharp.");
const lucide = require(path.join(modules, "lucide"));
const sharp = require(path.join(modules, "sharp"));
const output = path.join(__dirname, "../src/ProbablyStolenWorkshopUploader/Assets");
const icons = {
  undo: "Undo2", redo: "Redo2", bold: "Bold", italic: "Italic",
  underline: "Underline", strike: "Strikethrough", list: "List",
  ordered: "ListOrdered", quote: "Quote", code: "Code",
  check: "Check", previous: "ChevronLeft", next: "ChevronRight"
};
async function main() {
  fs.mkdirSync(output, { recursive: true });
  for (const [name, exportName] of Object.entries(icons)) {
    const nodes = lucide[exportName];
    if (!nodes) throw new Error("Missing Lucide icon " + exportName);
    const body = nodes.map(([tag, attrs]) => `<${tag} ${Object.entries(attrs)
      .map(([key, value]) => `${key}="${value}"`).join(" ")}/>`).join("");
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="#ffffff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${body}</svg>`;
    await sharp(Buffer.from(svg)).resize(72, 72).png().toFile(path.join(output, name + ".png"));
  }
  console.log("Generated " + Object.keys(icons).length + " Lucide toolbar icons.");
}
main().catch(error => { console.error(error); process.exitCode = 1; });

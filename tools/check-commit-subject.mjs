// One check of the first line for the local hook, pull request titles and pushed commits. Release Please
// ignores a first line that it cannot read, and the change would be missing from the changelog.

import { readFile } from "node:fs/promises";

// The types come from the Release Please settings, so the two cannot differ.
const config = JSON.parse(
  await readFile(new URL("../release-please-config.json", import.meta.url), "utf8"),
);
const types = config["changelog-sections"].map((section) => section.type);

const SUBJECT = new RegExp(String.raw`^(${types.join("|")})(\([a-z0-9./-]+\))?!?: .+`);

// An empty argument is rejected, but an empty line of the piped list is only the end of the list.
const subjects =
  process.argv.length > 2
    ? process.argv.slice(2)
    : (await readLines()).filter((line) => line.trim().length > 0);

const rejected = subjects.filter((subject) => !SUBJECT.test(subject.trim()));

if (rejected.length > 0) {
  for (const subject of rejected) {
    console.error(`Not a conventional subject: ${subject || "(empty)"}`);
  }
  console.error("See .github/commit-instructions.md for the types and the shape.");
  process.exit(1);
}

async function readLines() {
  let input = "";
  process.stdin.setEncoding("utf8");
  for await (const chunk of process.stdin) {
    input += chunk;
  }
  return input.split("\n");
}

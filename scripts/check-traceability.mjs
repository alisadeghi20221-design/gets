import fs from 'node:fs';

const files = ['docs/traceability/shared.md', 'docs/traceability/uams.md', 'docs/traceability/webgis-w.md'];
let failed = false;

for (const file of files) {
  const lines = fs.readFileSync(file, 'utf8').split(/\r?\n/);
  const ids = new Set();
  let rows = 0;
  let columns = 0;
  const statuses = {};
  for (const line of lines) {
    if (!line.startsWith('|')) { columns = 0; continue; }
    const cells = line.split(/(?<!\\)\|/).map((c) => c.trim());
    const data = cells.slice(1, -1);
    if (data.every((c) => /^:?-+:?$/.test(c))) continue;
    if (columns === 0) { columns = data.length; continue; }
    if (data.length !== columns) {
      console.error(`${file}: inconsistent column count (${data.length} != ${columns}) at: ${line.slice(0, 80)}`);
      failed = true;
      continue;
    }
    const id = data[0];
    if (!/^(?:U-\d+(?:\.\d+)?-\d+|W-\d+(?:\.\d+)?-\d+|D-\d+(?:\.\d+)?(?:-\d+)?|G\d\d-R\d\d|T\d\d|M\d)$/.test(id)) continue;
    rows++;
    if (ids.has(id)) { console.error(`${file}: duplicate id ${id}`); failed = true; }
    ids.add(id);
    if (file.endsWith('uams.md') && data.length === 10) statuses[data[6]] = (statuses[data[6]] ?? 0) + 1;
  }
  console.log(`${file}: ${rows} requirement rows, ${ids.size} unique ids${file.endsWith('uams.md') ? ', statuses=' + JSON.stringify(statuses) : ''}`);
  if (rows === 0) failed = true;
}

if (failed) process.exit(1);

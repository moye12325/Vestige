import {readFile, mkdir, copyFile, writeFile, readdir, rm} from 'node:fs/promises';
import {strict as assert} from 'node:assert';
import {fileURLToPath} from 'node:url';

process.chdir(fileURLToPath(new URL('.',import.meta.url)));
const out = '../dist/public/Vestige';
const version = (await readFile('../docs/releases/current.txt','utf8')).trim();
const files = ['index.html','en.html','style.css','site.js'];
const cameras = JSON.parse(await readFile('cameras.json','utf8'));
assert.equal(new Set(cameras.map(row=>row[3])).size,cameras.length);
const rows = cameras.map(([brand, model, format, id, size]) => {
  for (const value of [brand, model, format]) assert(/^[a-zA-Z0-9 ._-]+$/.test(value));
  assert(Number.isSafeInteger(id) && /^\d+×\d+$/.test(size));
  return `<li data-brand="${brand}"><b>${brand} ${model}</b> <span>${format} · #${id}</span> <span>${size}</span></li>`;
}).join('\n');
const pages = new Map();
for (const file of ['index.html','en.html']) {
  const html = await readFile(file,'utf8');
  assert(html.includes('<!-- camera rows -->'));
  pages.set(file,html.replace('<!-- camera rows -->', rows));
  assert(html.includes(`/releases/download/${version}/Vestige-${version}-win-x64.zip`), `Check download for ${file}`);
  for (const [,path] of html.matchAll(/(?:href|src|srcset|poster)="([^"#:]+)"/g)) {
    assert(path==='./' || files.includes(path) || /^assets\/[\w.-]+$/.test(path), path);
    if (path.startsWith('assets/')) await readFile(path);
  }
}
for (const asset of await readdir('assets',{withFileTypes:true})) {
  assert(asset.isFile() && /^[\w-]+\.(png|webp|jpg|svg|vtt|mp4)$/.test(asset.name));
  files.push('assets/'+asset.name);
}
await rm(out,{recursive:true,force:true});
await mkdir(out+'/assets',{recursive:true});
for (const file of files) {
  if (pages.has(file)) await writeFile(`${out}/${file}`, pages.get(file));
  else await copyFile(file,`${out}/${file}`);
}
console.log('Built', files.length, 'files for',version);

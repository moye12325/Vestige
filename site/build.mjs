import {readFile, mkdir, copyFile, readdir, rm} from 'node:fs/promises';
import {strict as assert} from 'node:assert';
import {fileURLToPath} from 'node:url';

process.chdir(fileURLToPath(new URL('.',import.meta.url)));
const out = '../dist/public/Vestige';
const version = (await readFile('../docs/releases/current.txt','utf8')).trim();
const files = ['index.html','en.html','style.css','site.js'];
for (const file of ['index.html','en.html']) {
  const html = await readFile(file,'utf8');
  assert(html.includes(`/releases/download/${version}/Vestige-${version}-win-x64.zip`), `Check download for ${file}`);
  for (const [,path] of html.matchAll(/(?:href|src|srcset)="([^"#:]+)"/g)) {
    assert(path==='./' || files.includes(path) || /^assets\/[\w.-]+$/.test(path), path);
    if (path.startsWith('assets/')) await readFile(path);
  }
}
for (const asset of await readdir('assets',{withFileTypes:true})) {
  assert(asset.isFile() && /^[\w-]+\.(png|webp|jpg|svg)$/.test(asset.name));
  files.push('assets/'+asset.name);
}
await rm(out,{recursive:true,force:true});
await mkdir(out+'/assets',{recursive:true});
for (const file of files) await copyFile(file,`${out}/${file}`);
console.log('Built', files.length, 'files for',version);

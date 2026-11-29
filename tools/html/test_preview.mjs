// 可单独运行的真实无界面浏览器契约；本地 HTTP 夹具，无外部 CDN 依赖。
import http from 'node:http';
import { spawn } from 'node:child_process';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { randomUUID, createHash } from 'node:crypto';
import assert from 'node:assert/strict';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const fixture = path.join(root, '.scratch/check-runs', `preview-fixture-${randomUUID()}`);
await mkdir(fixture, { recursive: true });
const server = http.createServer((request, response) => {
  if (request.url === '/broken.js') { response.writeHead(200, { 'Content-Type': 'application/javascript' }); response.end('throw new Error("初始化失败夹具")'); }
  else if (request.url === '/working.js') { response.writeHead(200, { 'Content-Type': 'application/javascript' }); response.end('document.addEventListener("DOMContentLoaded",()=>document.querySelector("main").prepend("INIT "))'); }
  else { response.writeHead(404); response.end('缺失脚本夹具'); }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const address = `http://127.0.0.1:${server.address().port}`;
const source = path.join(fixture, '测试.html');
const hash = bytes => createHash('sha256').update(bytes).digest('hex');
const reports = [];
async function run(script, offline, expected) {
  await writeFile(source, `<!doctype html><html><head><meta charset="utf-8"><script src="${address}/${script}"></script><style>body{margin:0}main{padding:12px;overflow-wrap:anywhere}</style></head><body><main id="input">${'真实预览正文和布局核验。'.repeat(25)}</main></body></html>`);
  const original = hash(await readFile(source));
  const args = [path.join(root, 'tools/html/preview_html.mjs'), '--file', source, '--outdir', fixture, '--section', 'input', '--width', '390', '--height', '800'];
  if (offline) args.push('--offline');
  const child = spawn(process.execPath, args, { windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
  let stdout = '', stderr = '';
  child.stdout.on('data', data => { stdout += data; }); child.stderr.on('data', data => { stderr += data; });
  const code = await new Promise((resolve, reject) => { child.on('exit', resolve); child.on('error', reject); });
  assert.ok(stdout, stderr);
  const report = JSON.parse(stdout);
  assert.equal(report.status, expected); assert.equal(code, expected === 'Passed' ? 0 : 1);
  assert.equal(hash(await readFile(source)), original, '预览修改了原 HTML');
  if (expected === 'Passed') {
    assert.equal(report.layout.width, 390); assert.equal(report.layout.height, 800);
    assert.equal(report.remoteScriptsVerified, !offline);
    if (!offline) assert.ok(report.layout.sample.startsWith('INIT'), '脚本没有实际初始化正文');
  } else assert.equal(report.remoteScriptsVerified, false);
  reports.push({ script, offline, status: report.status, error: report.error, report: path.join(report.output, 'preview.json') });
}
try {
  await run('missing.js', false, 'Failed');
  await run('broken.js', false, 'Failed');
  await run('working.js', false, 'Passed');
  await run('missing.js', true, 'Passed');
  await writeFile(path.join(fixture, 'contracts.json'), JSON.stringify(reports, null, 2));
  console.log(JSON.stringify({ status: 'Passed', cases: reports, fixture }, null, 2));
} finally { await new Promise(resolve => server.close(resolve)); }

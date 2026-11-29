// 本机 Edge / Chrome 无界面预览。使用 Node 内置 CDP 客户端，无 npm 依赖。
import { spawn } from 'node:child_process';
import { mkdir, readFile, writeFile, access } from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { createHash, randomUUID } from 'node:crypto';
import { setTimeout as pause } from 'node:timers/promises';

const args = process.argv.slice(2), options = {};
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--offline') options.offline = true;
  else if (['--file', '--outdir', '--width', '--height', '--section', '--browser'].includes(args[i])) options[args[i].slice(2)] = args[++i];
  else throw new Error(`未知参数：${args[i]}`);
}
if (!options.file || !options.outdir) throw new Error('需要 --file <HTML> --outdir <证据目录>；可选 --offline --section <ID> --width 390 --height 1600。');
const width = Number(options.width ?? 1440), height = Number(options.height ?? 1200);
if (!Number.isInteger(width) || width < 280 || width > 3840 || !Number.isInteger(height) || height < 400 || height > 6000) throw new Error('预览宽度须为 280–3840，高度须为 400–6000。');
const source = path.resolve(options.file), output = path.resolve(options.outdir, `preview-${randomUUID()}`);
await mkdir(output, { recursive: true });
const original = await readFile(source, 'utf8');
let target = source;
if (options.offline) {
  // 同目录 base 保持资源定位；离线模式仅验证正文和本地样式，不宣称远程脚本通过。
  target = path.join(output, 'offline.html');
  const base = pathToFileURL(path.dirname(source) + path.sep).href.replaceAll('"', '&quot;');
  await writeFile(target, original.replace(/<script\b[^>]*>[\s\S]*?<\/script>/gi, '').replace(/<head\b[^>]*>/i, tag => `${tag}<base href="${base}">`));
}
const candidates = [options.browser, process.env.KAGE_PREVIEW_BROWSER,
  path.join(process.env['ProgramFiles(x86)'] ?? '', 'Microsoft/Edge/Application/msedge.exe'),
  path.join(process.env.ProgramFiles ?? '', 'Google/Chrome/Application/chrome.exe')].filter(Boolean);
let browser;
for (const candidate of candidates) { try { await access(candidate); browser = candidate; break; } catch {} }
if (!browser) throw new Error('未找到浏览器；通过 --browser 指定 Edge 或 Chrome。');
const profile = path.join(output, 'profile');
const child = spawn(browser, ['--headless', '--disable-gpu', '--no-first-run', '--no-default-browser-check', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { windowsHide: true, stdio: ['ignore', 'ignore', 'pipe'] });
let childError, stderr = '';
child.on('error', error => { childError = error; });
child.stderr.on('data', value => { stderr = (stderr + value).slice(-12000); });
let ws, serial = 0;
const pending = new Map();
const scripts = new Map();
const scriptErrors = [];
const expectedScripts = [...original.matchAll(/<script\b[^>]*\bsrc\s*=\s*(?:"([^"]+)"|'([^']+)'|([^\s>]+))/gi)]
  .map(match => new URL(match[1] ?? match[2] ?? match[3], pathToFileURL(source)).href);
async function until(action, description, milliseconds = 20000) {
  const deadline = Date.now() + milliseconds;
  while (Date.now() < deadline) {
    if (childError) throw childError;
    const result = await action();
    if (result) return result;
    await pause(100);
  }
  throw new Error(`预览超时：${description}`);
}
function send(method, params = {}) {
  const id = ++serial;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { pending.delete(id); reject(new Error(`CDP 超时：${method}`)); }, 15000);
    pending.set(id, { resolve, reject, timer }); ws.send(JSON.stringify({ id, method, params }));
  });
}
async function evaluate(expression) {
  const result = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.text);
  return result.result.value;
}
const report = { source, mode: options.offline ? 'offline-content' : 'full-dependencies', remoteScriptsVerified: false, requestedViewport: { width, height }, status: 'Failed', browser, output, processId: child.pid };
try {
  const port = await until(async () => {
    try { return Number((await readFile(path.join(profile, 'DevToolsActivePort'), 'utf8')).split('\n')[0]); } catch { return null; }
  }, '等待独立浏览器');
  const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
  const page = targets.find(item => item.type === 'page');
  if (!page) throw new Error('浏览器没有可检查的页面。');
  ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => { ws.onopen = resolve; ws.onerror = reject; });
  ws.onmessage = event => {
    const message = JSON.parse(event.data), parameters = message.params;
    if (message.method === 'Network.requestWillBeSent' && parameters.type === 'Script') {
      const previous = scripts.get(parameters.requestId);
      scripts.set(parameters.requestId, { url: parameters.request.url, urls: [...(previous?.urls ?? []), parameters.request.url], loaded: false, status: null, error: null });
    }
    const script = parameters?.requestId && scripts.get(parameters.requestId);
    if (script && message.method === 'Network.responseReceived') script.status = parameters.response.status;
    if (script && message.method === 'Network.loadingFinished') script.loaded = true;
    if (script && message.method === 'Network.loadingFailed') script.error = parameters.errorText;
    if (message.method === 'Runtime.exceptionThrown') scriptErrors.push(parameters.exceptionDetails.exception?.description ?? parameters.exceptionDetails.text);
    const request = pending.get(message.id);
    if (!request) return;
    pending.delete(message.id); clearTimeout(request.timer);
    if (message.error) request.reject(new Error(message.error.message)); else request.resolve(message.result);
  };
  await send('Page.enable');
  await send('Network.enable');
  await send('Runtime.enable');
  await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
  await send('Page.navigate', { url: pathToFileURL(target).href });
  await until(() => evaluate('Boolean(document.body && document.readyState !== "loading" && document.body.innerText.trim().length > 50)'), '等待正文解析');
  if (!options.offline) {
    await until(() => evaluate('document.readyState === "complete" && [...document.querySelectorAll(".mermaid")].every(e => e.querySelector("svg") && !e.querySelector(".error-text"))'), '等待完整依赖与 Mermaid 绘制');
    await until(async () => {
      const observed = [...scripts.values()];
      if (scriptErrors.length) throw new Error(`脚本初始化失败：${scriptErrors.join('; ')}`);
      const failed = observed.find(script => script.error || (script.status !== null && script.status >= 400));
      if (failed) throw new Error(`脚本加载失败：${failed.url}；${failed.error ?? failed.status}`);
      if (expectedScripts.some(url => !observed.some(script => script.urls.includes(url) && script.loaded && script.status >= 200 && script.status < 400))) return false;
      return observed.every(script => script.loaded && script.status >= 200 && script.status < 400);
    }, '核验每个外部脚本与模块的加载结果');
    report.remoteScriptsVerified = true;
  }
  const selector = options.section ? `document.getElementById(${JSON.stringify(options.section)})` : 'document.querySelector("main") || document.body';
  report.layout = await evaluate(`(async () => {
    const element = ${selector}; if (!element) throw new Error("预览章节不存在");
    await document.fonts.ready; element.scrollIntoView({block:"start"});
    await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    const r = element.getBoundingClientRect(), style = getComputedStyle(element);
    return { width: innerWidth, height: innerHeight, scrollWidth: document.documentElement.scrollWidth,
      content: {x:r.x,y:r.y,width:r.width,height:r.height}, visible:style.display!=="none" && style.visibility!=="hidden" && Number(style.opacity)>0,
      textLength:element.innerText.trim().length, sample:element.innerText.trim().slice(0,160) };
  })()`);
  if (report.layout.width !== width || report.layout.height !== height) throw new Error('实际视口与请求不一致，截图不计为通过。');
  if (!report.layout.visible || report.layout.textLength < 50 || report.layout.content.width <= 0 || report.layout.content.height <= 0 || report.layout.content.y >= height || report.layout.content.y + report.layout.content.height <= 0) throw new Error('正文未在可视区域绘制。');
  if (report.layout.scrollWidth > width + 1) throw new Error(`页面横向溢出：${report.layout.scrollWidth} > ${width}`);
  const screenshot = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
  const bytes = Buffer.from(screenshot.data, 'base64');
  if (bytes.readUInt32BE(16) !== width || bytes.readUInt32BE(20) !== height) throw new Error('PNG 尺寸与实际视口不一致。');
  report.screenshot = path.join(output, 'preview.png');
  await writeFile(report.screenshot, bytes);
  report.sha256 = createHash('sha256').update(bytes).digest('hex'); report.status = 'Passed';
} catch (error) { report.error = error.message; report.browserLog = stderr; process.exitCode = 1; }
finally {
  report.scriptLoads = [...scripts.values()];
  report.scriptErrors = scriptErrors;
  if (ws?.readyState === WebSocket.OPEN) { try { await send('Browser.close'); } catch {} ws.close(); }
  for (const request of pending.values()) { clearTimeout(request.timer); request.reject(new Error('浏览器已关闭')); }
  if (child.exitCode === null) { await Promise.race([new Promise(resolve => child.once('exit', resolve)), pause(3000)]); }
  if (child.exitCode === null) child.kill();
  await writeFile(path.join(output, 'preview.json'), JSON.stringify(report, null, 2));
  console.log(JSON.stringify(report, null, 2));
}

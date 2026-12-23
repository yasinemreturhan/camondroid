// Reads the picture back through a portable OBS and through a browser using the virtual camera.
import { spawn, execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { chromium } from 'playwright-core';
import { root, sleep, startApp, startPhone, until } from './lib.mjs';

const median = a => a.sort((x, y) => x - y)[a.length >> 1];
const decode = `(source => { const c = new OffscreenCanvas(source.videoWidth || source.width, source.videoHeight || source.height), g = c.getContext('2d', { willReadFrequently: true });
  g.drawImage(source, 0, 0); const d = g.getImageData(0, Math.floor(c.height / 8), c.width, 1).data; let v = 0n;
  for (let b = 0; b < 40; b++) v = v << 1n | (d[Math.floor((b + .5) * c.width / 40) * 4 + 1] > 125 ? 1n : 0n);
  return { v: Number(v), w: c.width, h: c.height }; })`;
const age = (now, v) => Number(BigInt(Math.floor(now)) & 0xFFFFFFFFFFn) - v;

async function obs(phone) {
  const dir = join(root, 'build/obs'), cfg = join(dir, 'config/obs-studio');
  rmSync(join(dir, 'config'), { recursive: true, force: true });
  mkdirSync(join(cfg, 'plugin_config/obs-websocket'), { recursive: true });
  writeFileSync(join(cfg, 'plugin_config/obs-websocket/config.json'), JSON.stringify({ first_load: false, server_enabled: true, server_port: 45999, auth_required: false, alerts_enabled: false }));
  for (const f of ['global.ini', 'user.ini']) writeFileSync(join(cfg, f), '[General]\nFirstRun=true\nInfoIncrement=99\nEnableAutoUpdates=false\n');
  cpSync(join(root, 'build/native/obs/telekadraj.dll'), join(dir, 'obs-plugins/64bit/telekadraj.dll'));
  cpSync(join(root, 'windows/native/locale'), join(dir, 'data/obs-plugins/telekadraj/locale'), { recursive: true });
  const child = spawn(join(dir, 'bin/64bit/obs64.exe'), ['--portable', '--multi', '--minimize-to-tray', '--disable-shutdown-check', '--disable-updater'], { cwd: join(dir, 'bin/64bit') });
  try {
    const ws = await until('obs-websocket', () => new Promise((ok, no) => { const w = new WebSocket('ws://127.0.0.1:45999'); w.onmessage = () => ok(w); w.onerror = no; }), 25000);
    const waiting = new Map();
    let id = 0;
    const ready = new Promise(r => { ws.onmessage = e => { const m = JSON.parse(e.data); if (m.op === 2) r(); if (m.op === 7) waiting.get(m.d.requestId)(m.d); }; });
    ws.send(JSON.stringify({ op: 1, d: { rpcVersion: 1 } }));
    await ready;
    const call = (requestType, requestData = {}) => new Promise(r => { const requestId = String(++id); waiting.set(requestId, r); ws.send(JSON.stringify({ op: 6, d: { requestType, requestId, requestData } })); });
    const scene = await until('obs scene', async () => (await call('GetCurrentProgramScene')).responseData?.sceneName);
    const made = await call('CreateInput', { sceneName: scene, inputName: 'cam', inputKind: 'telekadraj_source', inputSettings: { camera: 1 } });
    if (!made.requestStatus.result) throw Error('OBS: ' + made.requestStatus.comment);
    await sleep(1500);
    const ages = [];
    let size;
    for (let i = 0; i < 25; i++) {
      const asked = performance.timeOrigin + performance.now();
      const r = await call('GetSourceScreenshot', { sourceName: 'cam', imageFormat: 'jpg', imageCompressionQuality: 90 });
      const got = await phone.page.evaluate(`fetch(${JSON.stringify(r.responseData.imageData)}).then(r => r.blob()).then(createImageBitmap).then(${decode})`);
      size = `${got.w}x${got.h}`;
      ages.push(age(asked, got.v));
      await sleep(37);
    }
    ws.close();
    return { size, p50: median(ages), min: Math.min(...ages), max: Math.max(...ages) };
  } finally { child.kill(); }
}

async function virtualCamera() {
  const dll = join(root, 'build/native/x64/telekadraj-camera.dll');
  const registered = process.env.TELEKADRAJ_INSTALLED; // otherwise needs an elevated shell
  if (!registered) execFileSync('regsvr32', ['/s', dll]);
  let browser;
  try {
    browser = await chromium.launch({ channel: 'msedge', headless: true });
    const context = await browser.newContext({ permissions: ['camera'], ignoreHTTPSErrors: true });
    const p = await context.newPage();
    await p.goto('https://127.0.0.1:45990/');
    return await p.evaluate(`(async () => {
      (await navigator.mediaDevices.getUserMedia({ video: true }).catch(() => null))?.getTracks().forEach(t => t.stop());
      const all = (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'videoinput');
      const d = all.find(d => d.label.startsWith('Telekadraj 1'));
      if (!d) return { error: 'not listed', all: all.map(d => d.label) };
      const s = await navigator.mediaDevices.getUserMedia({ video: { deviceId: { exact: d.deviceId }, width: 1920, height: 1080, frameRate: 30 } });
      const v = document.createElement('video'); v.muted = true; v.srcObject = s; await v.play();
      await new Promise(r => setTimeout(r, 1000));
      const ages = []; let size; const began = performance.now();
      while (ages.length < 90) await new Promise(r => v.requestVideoFrameCallback(() => { const g = ${decode}(v); size = g.w + 'x' + g.h;
        ages.push(Number(BigInt(Math.floor(performance.timeOrigin + performance.now())) & 0xFFFFFFFFFFn) - g.v); r(); }));
      const fps = Math.round(90000 / (performance.now() - began));
      ages.sort((a, b) => a - b);
      return { size, fps, p50: ages[45], min: ages[0], max: ages[89], devices: all.map(d => d.label) };
    })()`);
  } finally {
    await browser?.close();
    if (!registered) execFileSync('regsvr32', ['/s', '/u', dll]);
  }
}

if (!existsSync(join(root, 'build/obs/bin'))) for (const d of ['bin', 'core', 'data', 'obs-plugins']) { const from = join(process.env.ProgramFiles, 'obs-studio', d); if (existsSync(from)) cpSync(from, join(root, 'build/obs', d), { recursive: true }); }
const app = await startApp();
const a = await app.launch();
let failed = false;
try {
  const phone = await startPhone(a.url);
  await phone.connected();
  await sleep(2500);
  const results = await Promise.allSettled([obs(phone), virtualCamera()]);
  ['OBS', 'virtual camera'].forEach((n, i) => { const r = results[i]; console.log(n, r.status === 'fulfilled' ? JSON.stringify(r.value) : 'FAILED ' + r.reason.message); failed ||= r.status !== 'fulfilled' || !(r.value.p50 < 200); });
  await phone.close();
} finally { await a.quit(); app.cleanup(); }
process.exit(failed ? 1 : 0);

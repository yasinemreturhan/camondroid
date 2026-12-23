import { spawn, execFile } from 'node:child_process';
import dgram from 'node:dgram';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir, homedir } from 'node:os';
import { join } from 'node:path';
import { chromium } from 'playwright-core';

export const root = join(import.meta.dirname, '..');
process.env.DOTNET_ROOT ??= join(homedir(), 'tools/dotnet');
export const sleep = ms => new Promise(r => setTimeout(r, ms));
export async function until(what, check, ms = 20000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(100)) { const v = await check().catch(() => null); if (v) return v; }
  throw Error('timeout: ' + what);
}

export async function startApp({ port = 45990, cdp = 20000 + Math.floor(Math.random() * 20000), exe = process.env.TELEKADRAJ_EXE ?? join(root, 'windows/Telekadraj/bin/Release/net10.0-windows/win-x64/Telekadraj.exe') } = {}) {
  const data = mkdtempSync(join(tmpdir(), 'telekadraj-'));
  const launch = async () => {
    const child = spawn(exe, { env: { ...process.env, TELEKADRAJ_DATA: data, TELEKADRAJ_PORT: String(port), TELEKADRAJ_BROWSER_ARGS: `--remote-debugging-port=${cdp}` } });
    const browser = await until('app window', () => chromium.connectOverCDP(`http://127.0.0.1:${cdp}`), 12000);
    const page = await until('app page', async () => browser.contexts()[0].pages().find(p => p.url().includes('telekadraj.app')));
    page.on('console', m => ['warning', 'error'].includes(m.type()) && console.log('  [app]', m.text()));
    page.on('pageerror', e => console.log('  [app error]', e.message));
    const url = await until('qr', () => page.evaluate(() => document.getElementById('qr').dataset.url));
    return { page, url, child, async quit() { child.kill(); await browser.close().catch(() => {}); await sleep(1500); } };
  };
  return { launch, data, cleanup: () => { try { rmSync(data, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); } catch {} } };
}

// Replaces the camera with a canvas that shows the current time as a barcode, plus a test tone as microphone.
function fakeCamera() {
  navigator.mediaDevices.enumerateDevices = async () => [{ kind: 'videoinput', deviceId: 'back', label: 'Back' }, { kind: 'videoinput', deviceId: 'front', label: 'Front' }];
  navigator.mediaDevices.getUserMedia = async c => {
    if (c.audio) {
      const ctx = new AudioContext({ sampleRate: 48000 }), o = ctx.createOscillator(), d = ctx.createMediaStreamDestination();
      o.frequency.value = 1000; o.connect(d); o.start(); await ctx.resume();
      return d.stream;
    }
    const cv = document.createElement('canvas');
    [cv.width, cv.height] = [c.video.width.ideal, c.video.height.ideal].map(Math.round);
    const g = cv.getContext('2d', { alpha: false });
    const stream = cv.captureStream(0), track = stream.getVideoTracks()[0];
    let n = 0;
    const draw = () => {
      const w = cv.width / 40;
      g.fillStyle = `hsl(${n++ % 360} 40% 40%)`; g.fillRect(0, 0, cv.width, cv.height);
      for (let i = 0; i < 60; i++) { g.fillStyle = `hsl(${i * 37 + n} 60% 50%)`; g.fillRect((i * 97 + n * 7) % cv.width, cv.height * .4 + (i * 53) % (cv.height * .5), 90, 60); }
      let v = BigInt(Math.floor(performance.timeOrigin + performance.now())) & 0xFFFFFFFFFFn;
      for (let b = 39; b >= 0; b--, v >>= 1n) { g.fillStyle = v & 1n ? '#fff' : '#000'; g.fillRect(b * w, 0, w + 1, cv.height / 4); }
      track.requestFrame();
    };
    const timer = setInterval(() => track.readyState === 'live' ? draw() : clearInterval(timer), 1000 / c.video.frameRate.ideal);
    draw();
    track.getSettings = () => ({ deviceId: c.video.deviceId?.exact ?? 'back', facingMode: 'environment' });
    return stream;
  };
}

export async function startPhone(url, quality = '1080p30', prepare = null) {
  const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--autoplay-policy=no-user-gesture-required', '--disable-features=WebRtcHideLocalIpsWithMdns'] });
  const context = await browser.newContext({ ignoreHTTPSErrors: true, locale: 'tr-TR' });
  await context.addInitScript(fakeCamera);
  await context.addInitScript(q => { localStorage.quality ??= q; }, quality);
  const page = await context.newPage();
  page.on('console', m => m.type() === 'warning' && console.log('  [phone]', m.text()));
  await prepare?.(page);
  await page.goto(url);
  await page.click('#go');
  return { page, connected: ms => until('phone connected', () => page.evaluate(() => channel?.readyState === 'open'), ms), close: () => browser.close() };
}

export const probe = (camera = 1, seconds = 6) => new Promise(done =>
  execFile(join(root, 'build/native/tests/probe.exe'), [String(camera), String(seconds)], (e, out) => done(JSON.parse(out || '{}'))));

// Forwards UDP in order. Every so often everything waits, then arrives at once.
export async function wifi() {
  const sockets = [], net = { stall: 0, every: 250 };
  let blockedUntil = 0;
  const timer = setInterval(() => { if (net.stall && Math.random() < 10 / net.every) blockedUntil = Math.max(blockedUntil, Date.now() + net.stall * (.5 + Math.random() / 2)); }, 10);
  const queue = [];
  const pump = setInterval(() => { while (queue.length && Date.now() >= blockedUntil) queue.shift()(); }, 1);
  net.open = async (host, port) => {
    const s = dgram.createSocket('udp4'); sockets.push(s);
    let phone;
    s.on('message', (m, from) => {
      const toPc = !(from.address === host && from.port === port);
      if (toPc) phone = from;
      const to = toPc ? { address: host, port } : phone;
      if (to) queue.push(() => s.send(m, to.port, to.address));
    });
    await new Promise(r => s.bind(0, '0.0.0.0', r));
    return s.address().port;
  };
  net.join = async page => {
    await page.exposeFunction('relay', net.open);
    await page.addInitScript(() => {
      const real = window.fetch;
      window.fetch = async (u, o) => {
        if (!String(u).includes('/api/connect')) return real(u, o);
        const b = JSON.parse(o.body);
        b.sdp = b.sdp.replace(/^a=candidate.*\r\n/gm, '');
        const j = await (await real(u, { ...o, body: JSON.stringify(b) })).json();
        const line = j.sdp?.match(/^a=candidate:\S+ 1 udp \S+ (\d+\.\d+\.\d+\.\d+) (\d+) typ host.*$/im);
        if (line) {
          const port = await window.relay(line[1], +line[2]);
          j.sdp = j.sdp.replace(/^a=candidate.*\r\n/gm, '').replace(/^(a=ice-ufrag)/gm, `a=candidate:1 1 udp 2122260223 ${line[1]} ${port} typ host\r\n$1`);
        }
        return new Response(JSON.stringify(j));
      };
    });
  };
  net.close = () => { clearInterval(timer); clearInterval(pump); sockets.forEach(s => s.close()); };
  return net;
}

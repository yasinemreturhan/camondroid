// Browser phones -> Telekadraj.exe -> shared memory. No hardware needed.
import { execFileSync } from 'node:child_process';
import { join } from 'node:path';
import { probe, root, sleep, startApp, startPhone, until } from './lib.mjs';

const app = await startApp();
let a = await app.launch(), failed = false;
const check = (what, ok, extra = '') => { console.log(ok ? 'ok  ' : 'FAIL', what, typeof extra === 'string' ? extra : JSON.stringify(extra)); failed ||= !ok; };
const pick = ({ fps, w, h, p50, p95, max, maxGap, unread }) => ({ fps, w, h, p50, p95, max, maxGap, unread });
const phones = [];
try {
  const api = (body) => phones[0].page.evaluate(b => fetch('/api/connect', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(b) }).then(r => r.status), body);
  const one = await startPhone(a.url);
  phones.push(one);
  await one.connected();
  await sleep(3000);
  let p = await probe(1, 8);
  check('1080p30 delay', p.p50 < 60 && p.p95 < 100 && p.fps > 28 && p.w === 1920, pick(p));

  check('wrong pairing key is refused', await api({ id: 'intruder1', key: 'x', sdp: 'v=0' }) === 401);
  check('wrong token is refused', await api({ id: await one.page.evaluate(() => localStorage.id), token: 'x', sdp: 'v=0' }) === 401);
  check('missing fields are refused', await api({ id: 'a' }) === 400);

  await one.page.click('#rotate');
  await sleep(500);
  p = await probe(1, 1);
  check('rotate from phone', p.w === 1080 && p.h === 1920, pick(p));
  await a.page.evaluate(() => changeView(cams.get(1), { rotation: 180, mirror: true }));
  await sleep(300);
  p = await probe(1, 2);
  check('rotate and mirror from PC keeps up', p.w === 1920 && p.fps > 28 && p.unread > 0, pick(p));
  await a.page.evaluate(() => changeView(cams.get(1), { rotation: 0, mirror: false }));

  // Turning the phone changes the angle it reports; pretend that by changing what the PC last saw.
  const pc = f => a.page.evaluate(f);
  await pc(() => { [...document.querySelectorAll('#panel button')].find(b => b.textContent === T.lock).click(); });
  await pc(() => { const c = cams.get(1); c.rotation = 90; });
  p = await probe(1, 1);
  check('locked picture ignores rotation', p.w === 1920 && await pc(() => cams.get(1).locked === 0), pick(p));
  await one.page.click('#rotate');
  await sleep(400);
  p = await probe(1, 1);
  check('rotate button works while locked', p.w === 1080 && await pc(() => cams.get(1).locked === 90), pick(p));
  await pc(() => { changeView(cams.get(1), { rotation: 90, locked: null }); });
  await sleep(400);
  check('unlocking follows the phone again', (await probe(1, 1)).w === 1080);
  await pc(() => changeView(cams.get(1), { rotation: 0, locked: 0 }));

  check('microphone is off by default', (await probe(1, 1)).audioSamples === 0);
  await a.page.evaluate(() => set(cams.get(1), 'mic', true));
  await sleep(1000);
  p = await probe(1, 2);
  check('microphone from PC', p.audioSamples > 80000 && p.audioPeak > .2, { samples: p.audioSamples, peak: p.audioPeak });
  await a.page.screenshot({ path: join(root, 'build/mic-none.png') });
  if (await pc(() => !cable)) {
    check('nothing plays on the speakers without a virtual cable', await pc(() => cams.get(1).speaker.paused));
    // Stand-in for VB-CABLE: a real output of this PC under the cable's name, silenced.
    const routed = await pc(async () => {
      const real = await navigator.mediaDevices.enumerateDevices(), out = real.find(d => d.kind === 'audiooutput' && !['default', 'communications'].includes(d.deviceId));
      if (!out) return null;
      cams.get(1).speaker.volume = 0;
      navigator.mediaDevices.enumerateDevices = async () => [{ kind: 'audiooutput', deviceId: out.deviceId, label: 'CABLE Input (VB-Audio Virtual Cable)' }];
      await findCable();
      await new Promise(r => setTimeout(r, 1500));
      const s = cams.get(1).speaker, on = { named: !!out.label, sink: s.sinkId === out.deviceId, playing: !s.paused && s.currentTime > .5 };
      set(cams.get(1), 'mic', false); await new Promise(r => setTimeout(r, 300)); on.stops = s.paused;
      set(cams.get(1), 'mic', true); await new Promise(r => setTimeout(r, 500)); on.resumes = !s.paused;
      return on;
    });
    if (routed) check('phone sound plays into the virtual cable', Object.values(routed).every(Boolean), routed); else console.log('skip  no sound output on this PC');
    await a.page.screenshot({ path: join(root, 'build/mic-cable.png') });
  }

  await a.page.evaluate(() => set(cams.get(1), 'quality', '1080p60'));
  await sleep(3000);
  p = await probe(1, 6);
  check('1080p60 delay', p.fps > 54 && p.p50 < 60 && p.p95 < 100, pick(p));

  const window = n => execFileSync('powershell', ['-NoProfile', '-Command', `Add-Type -Name W -Namespace U -MemberDefinition '[DllImport("user32")] public static extern bool ShowWindow(System.IntPtr h, int n);'; [U.W]::ShowWindow((Get-Process -Id ${a.child.pid}).MainWindowHandle, ${n})`]);
  window(6);
  await sleep(1500);
  p = await probe(1, 5);
  check('minimised window keeps full speed', p.fps > 54 && p.p50 < 60, pick(p));
  window(9);

  await a.page.evaluate(() => set(cams.get(1), 'quality', '720p30'));
  phones.push(...await Promise.all([2, 3, 4].map(() => startPhone(a.url, '720p30'))));
  await Promise.all(phones.map(x => x.connected()));
  await sleep(2500);
  const all = await Promise.all([1, 2, 3, 4].map(n => probe(n, 5)));
  const encoded = await Promise.all(phones.map(x => x.page.evaluate(async () => [...(await pc.getStats()).values()].find(s => s.type === 'outbound-rtp' && s.kind === 'video').framesPerSecond)));
  check('four phones at once', all.every((x, i) => x.fps > Math.min(28, encoded[i] - 2) && x.fps > 20 && x.p50 < 80), { received: all.map(x => [x.fps, x.p50]), encoded });
  await a.page.screenshot({ path: join(root, 'build/four.png') });
  const fifth = await startPhone(a.url, '720p30');
  phones.push(fifth);
  check('fifth phone gets a clear message', await until('message', () => fifth.page.evaluate(() => document.getElementById('intro').textContent.includes('4'))));
  await Promise.all(phones.splice(1).map(x => x.close()));
  await until('slots freed', () => a.page.evaluate(() => cams.size === 1), 12000);
  check('closed phones disappear', true);

  await a.quit();
  a = await app.launch();
  await until('reconnect', () => a.page.evaluate(() => cams.get(1)?.state));
  check('phone reconnects by itself after restart', true);
  check('rotation lock is remembered', await a.page.evaluate(() => cams.get(1).locked === 0));
  await a.page.evaluate(() => { say(cams.get(1), { t: 'forget' }); send({ t: 'forget', phone: cams.get(1).phone }); });
  await until('forgotten', () => one.page.evaluate(() => !localStorage.token && !running));
  check('forget removes the pairing', true);
} catch (e) { check(e.message, false); } finally {
  await Promise.all(phones.map(x => x.close()));
  await a.quit();
  app.cleanup();
}
process.exit(failed ? 1 : 0);

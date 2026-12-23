// Flash and beep at the same moment on the phone, record in OBS, compare them in the recorded file.
import { spawn } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { root, sleep, startApp, startPhone, until, wifi } from './lib.mjs';

const dir = join(root, 'build/obs'), cfg = join(dir, 'config/obs-studio');
for (const d of ['bin', 'core', 'data', 'obs-plugins']) { const from = join(process.env.ProgramFiles, 'obs-studio', d); if (existsSync(from) && !existsSync(join(dir, d))) cpSync(from, join(dir, d), { recursive: true }); }
rmSync(join(dir, 'config'), { recursive: true, force: true });
mkdirSync(join(cfg, 'plugin_config/obs-websocket'), { recursive: true });
writeFileSync(join(cfg, 'plugin_config/obs-websocket/config.json'), JSON.stringify({ first_load: false, server_enabled: true, server_port: 45999, auth_required: false, alerts_enabled: false }));
for (const f of ['global.ini', 'user.ini']) writeFileSync(join(cfg, f), '[General]\nFirstRun=true\nInfoIncrement=99\nEnableAutoUpdates=false\n');
cpSync(join(root, 'build/native/obs/telekadraj.dll'), join(dir, 'obs-plugins/64bit/telekadraj.dll'));
cpSync(join(root, 'windows/native/locale'), join(dir, 'data/obs-plugins/telekadraj/locale'), { recursive: true });

mkdirSync(join(cfg, 'basic/profiles/Test'), { recursive: true });
writeFileSync(join(cfg, 'user.ini'), '[General]\nFirstRun=true\nInfoIncrement=99\nEnableAutoUpdates=false\n[Basic]\nProfile=Test\nProfileDir=Test\n');
writeFileSync(join(cfg, 'basic/profiles/Test/basic.ini'), `[General]\nName=Test\n[Output]\nMode=Simple\n[SimpleOutput]\nFilePath=${dir.replaceAll('\\', '/')}\nRecFormat2=mp4\nRecQuality=Small\nRecEncoder=x264\n[Video]\nBaseCX=1920\nBaseCY=1080\nOutputCX=640\nOutputCY=360\nFPSType=0\nFPSCommon=60\n`);

const app = await startApp(), a = await app.launch(), net = await wifi();
let obs, failed = false;
const check = (what, ok, extra) => { console.log(ok ? 'ok  ' : 'FAIL', what, JSON.stringify(extra)); failed ||= !ok; };
try {
  const phone = await startPhone(a.url, '1080p30', net.join);
  await phone.connected();
  await phone.page.evaluate(async () => {
    // One clock for both: the beep is scheduled, and the frame turns white when the audio clock reaches it.
    const ctx = new AudioContext({ sampleRate: 48000, latencyHint: 'interactive' }), out = ctx.createMediaStreamDestination(), o = ctx.createOscillator(), g = ctx.createGain();
    o.frequency.value = 1000; g.gain.value = 0; o.connect(g).connect(out); o.start(); await ctx.resume();
    const cv = document.createElement('canvas'); cv.width = 1920; cv.height = 1080;
    const c = cv.getContext('2d', { alpha: false }), v = cv.captureStream(0).getVideoTracks()[0];
    let next = Math.ceil(ctx.currentTime) + 1, planned = 0;
    setInterval(() => {
      const t = ctx.currentTime;
      if (planned !== next) { g.gain.setValueAtTime(.8, next); g.gain.setValueAtTime(0, next + .1); planned = next; }
      const on = t >= next && t < next + .1;
      if (t >= next + .1) next += 1;
      c.fillStyle = on ? '#fff' : '#000'; c.fillRect(0, 0, 1920, 1080);
      c.fillStyle = '#777'; c.fillRect(Math.random() * 60, 1040, 30, 30);
      v.requestFrame();
    }, 8);
    audio = out.stream.getAudioTracks()[0]; mic = true;
    window.steady = () => { next = Infinity; g.gain.cancelScheduledValues(0); g.gain.setValueAtTime(.5, ctx.currentTime); };
    await sender('video').replaceTrack(v); await sender('audio').replaceTrack(audio); update();
  });
  obs = spawn(join(dir, 'bin/64bit/obs64.exe'), ['--portable', '--multi', '--minimize-to-tray', '--disable-shutdown-check', '--disable-updater'], { cwd: join(dir, 'bin/64bit') });
  const ws = await until('obs', () => new Promise((ok, no) => { const w = new WebSocket('ws://127.0.0.1:45999'); w.onmessage = () => ok(w); w.onerror = no; }), 25000);
  const waiting = new Map(); let id = 0;
  const ready = new Promise(r => { ws.onmessage = e => { const m = JSON.parse(e.data); if (m.op === 2) r(); if (m.op === 7) waiting.get(m.d.requestId)(m.d); }; });
  ws.send(JSON.stringify({ op: 1, d: { rpcVersion: 1 } })); await ready;
  const call = (requestType, requestData = {}) => new Promise((ok, no) => { const requestId = String(++id); waiting.set(requestId, d => d.requestStatus.result ? ok(d.responseData) : no(Error(requestType + ': ' + d.requestStatus.comment))); ws.send(JSON.stringify({ op: 6, d: { requestType, requestId, requestData } })); });
  const scene = await until('scene', async () => (await call('GetCurrentProgramScene')).sceneName);
  await call('CreateInput', { sceneName: scene, inputName: 'pcmic', inputKind: 'wasapi_input_capture', inputSettings: {} });
  await call('CreateInput', { sceneName: scene, inputName: 'manual', inputKind: 'wasapi_input_capture', inputSettings: {} });
  await call('SetInputAudioSyncOffset', { inputName: 'manual', inputAudioSyncOffset: 120 });
  await call('CreateInput', { sceneName: scene, inputName: 'cam', inputKind: 'telekadraj_source', inputSettings: { camera: 1, auto_sync: !process.argv.includes('--off') } });
  await sleep(7000);
  const offset = (await call('GetInputAudioSyncOffset', { inputName: 'pcmic' })).inputAudioSyncOffset;
  const numbers = await a.page.evaluate(() => { const c = cams.get(1); return { video: Math.round(c.latency), audio: Math.round(c.soundLatency ?? -1) }; });
  await call('StartRecord'); await until('recording', async () => (await call('GetRecordStatus')).outputActive, 8000); await sleep(12000);
  const file = (await call('StopRecord')).outputPath; await sleep(1000);
  const r = await phone.page.evaluate(async b64 => {
    const bytes = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
    const pcm = (await new OfflineAudioContext(1, 48000, 48000).decodeAudioData(bytes.slice().buffer)), d = pcm.getChannelData(0), beeps = [], flashes = [];
    for (let i = 0, last = -48000; i < d.length; i++) if (Math.abs(d[i]) > .15) { if (i - last > 24000) beeps.push(i / pcm.sampleRate); last = i; }
    const v = document.createElement('video'); v.muted = true; v.src = URL.createObjectURL(new Blob([bytes], { type: 'video/mp4' }));
    const g = new OffscreenCanvas(64, 36).getContext('2d', { willReadFrequently: true });
    let lit = false;
    const step = (_, m) => { g.drawImage(v, 0, 0, 64, 36); const on = g.getImageData(32, 12, 1, 1).data[0] > 125; if (on && !lit) flashes.push(m.mediaTime); lit = on; v.requestVideoFrameCallback(step); };
    v.requestVideoFrameCallback(step); v.playbackRate = .5; await v.play(); await new Promise(r => { v.onended = r; });
    return { beeps, flashes };
  }, readFileSync(file).toString('base64'));
  rmSync(file);
  // positive = sound late
  const diff = r.flashes.map(f => r.beeps.reduce((b, x) => Math.abs(x - f) < Math.abs(b - f) ? x : b, 1e9) - f).filter(x => Math.abs(x) < .5).map(x => Math.round(x * 1000)).sort((x, y) => x - y);
  const own = (await call('GetInputAudioSyncOffset', { inputName: 'cam' })).inputAudioSyncOffset;
  console.log('     offsets', JSON.stringify({ own, pcmic: offset, ...numbers }));
  check('phone sound matches picture in the OBS recording', diff.length > 7 && Math.abs(diff[diff.length >> 1]) <= 25 && Math.abs(diff[0]) <= 50 && Math.abs(diff.at(-1)) <= 50, { median: diff[diff.length >> 1], all: diff });
  check('PC microphone is delayed automatically', offset > 0 && Math.abs(offset - numbers.video) < 40, { offset, ...numbers });
  const offsetOf = async inputName => (await call('GetInputAudioSyncOffset', { inputName })).inputAudioSyncOffset;
  check('an offset set by hand is left alone', await offsetOf('manual') === 120, await offsetOf('manual'));
  // A steady tone over a stalling network: every cut or jump in the recording is something a listener hears.
  for (const inputName of ['pcmic', 'manual']) await call('SetInputMute', { inputName, inputMuted: true });
  await phone.page.evaluate(() => steady());
  for (const stall of [0, 60]) {
    net.stall = stall;
    await sleep(3000);
    await call('StartRecord'); await until('recording', async () => (await call('GetRecordStatus')).outputActive, 8000); await sleep(12000);
    const file = (await call('StopRecord')).outputPath; await sleep(1000);
    const cuts = await phone.page.evaluate(async b64 => {
      const d = (await new OfflineAudioContext(1, 48000, 48000).decodeAudioData(Uint8Array.from(atob(b64), c => c.charCodeAt(0)).buffer)).getChannelData(0), N = 480, out = [];
      let last, lastAt = -99;
      for (let b = 50; b < d.length / N - 50; b++) {
        let x = 0, y = 0;
        for (let i = 0; i < N; i++) { const p = 2 * Math.PI * i / 48; x += d[b * N + i] * Math.cos(p); y += d[b * N + i] * Math.sin(p); }
        const amp = Math.hypot(x, y) / N * 2, ph = Math.atan2(y, x), jump = last === undefined ? 0 : Math.abs(Math.atan2(Math.sin(ph - last), Math.cos(ph - last)));
        if ((amp < .25 || jump > .4) && b - lastAt > 5) { out.push(+(b / 100).toFixed(2)); lastAt = b; }
        last = ph;
      }
      return { cuts: out, seconds: d.length / 48000 };
    }, readFileSync(file).toString('base64'));
    rmSync(file);
    const lag = await a.page.evaluate(() => { const c = cams.get(1); return Math.round(c.soundLatency - c.latency); });
    check(`steady tone in OBS, network stalls of ${stall} ms`, cuts.cuts.length <= 1, { ...cuts, lag, own: await offsetOf('cam') });
  }
  net.stall = 0;
  await call('RemoveInput', { inputName: 'cam' });
  await sleep(1500);
  check('removing the camera restores the microphone', await offsetOf('pcmic') === 0, await offsetOf('pcmic'));
  ws.close();
  await phone.close();
} catch (e) { check(e.message, false); } finally { obs?.kill(); await a.quit(); net.close(); app.cleanup(); }
process.exit(failed ? 1 : 0);

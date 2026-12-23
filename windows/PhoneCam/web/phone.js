'use strict';
const $ = id => document.getElementById(id);
const TR = navigator.language.startsWith('tr');
const L = (tr, en) => TR ? tr : en;
const hash = new URLSearchParams(location.hash.slice(1));
const store = localStorage;
if (!store.id) store.id = [...crypto.getRandomValues(new Uint8Array(12))].map(b => b.toString(16).padStart(2, '0')).join('');
if (hash.get('k')) store.key = hash.get('k');

const iPhone = /iPhone/.test(navigator.userAgent), iPad = /iPad/.test(navigator.userAgent) || (/Mac/.test(navigator.userAgent) && navigator.maxTouchPoints > 1);
const name = iPhone ? 'iPhone' : iPad ? 'iPad' : (navigator.userAgent.match(/Android [\d.]+; ([^;)]+)/)?.[1] ?? L('Telefon', 'Phone'));
const QUALITIES = ['1080p30', '1080p60', '720p30', '720p60'];

let pc, channel, video, audio, running = false, attempt = 0, wake, enc = 10, lastEnc;
let lenses = [], lens = '', quality = QUALITIES.includes(store.quality) ? store.quality : '1080p30', view = { rotation: 0, mirror: false };
let zoom = null, light = null, torch = null, mic = false;

$('intro').textContent = L('Kamera görüntün yalnızca bilgisayarına gider. Yayın sırasında bu sayfa açık kalmalı.', 'Your camera only goes to your computer. Keep this page open while streaming.');
$('go').textContent = L('Kamerayı başlat', 'Start camera');
$('torch').textContent = L('Flaş', 'Light');
$('mic').textContent = L('Mikrofon', 'Mic');
$('rotate').textContent = L('Döndür', 'Rotate');
$('mirror').textContent = L('Aynala', 'Mirror');
$('stop').textContent = L('Durdur', 'Stop');
const status = t => { $('status').textContent = t; };

async function openCamera(id) {
  const [h, fps] = quality.split('p').map(Number);
  video?.stop(); // phones cannot open two cameras at once
  const stream = await navigator.mediaDevices.getUserMedia({
    video: { ...(id ? { deviceId: { exact: id } } : { facingMode: 'environment' }), width: { ideal: h * 16 / 9 }, height: { ideal: h }, frameRate: { ideal: fps } },
  });
  video = stream.getVideoTracks()[0];
  video.contentHint = 'motion';
  video.onended = () => running && restartCamera();
  const devices = (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'videoinput' && d.deviceId);
  lenses = devices.map((d, i) => ({ id: d.deviceId, label: d.label || `${L('Kamera', 'Camera')} ${i + 1}` }));
  const s = video.getSettings(), c = video.getCapabilities?.() ?? {};
  lens = s.deviceId ?? id ?? '';
  zoom = c.zoom?.max > c.zoom?.min ? [c.zoom.min, Math.min(c.zoom.max, 10), s.zoom ?? 1] : null;
  light = c.exposureCompensation?.max > 0 ? [c.exposureCompensation.min, c.exposureCompensation.max, s.exposureCompensation ?? 0] : null;
  torch = c.torch ? false : null;
  $('video').srcObject = stream;
  $('video').className = s.facingMode === 'user' ? 'front' : '';
  await sender('video')?.replaceTrack(video);
  await tune();
  update();
}

const sender = kind => pc?.getTransceivers().find(t => t.receiver.track.kind === kind)?.sender;

async function restartCamera() {
  try { await openCamera(lens); } catch { try { await openCamera(''); } catch { setTimeout(() => running && restartCamera(), 1500); } }
}

// Keep the picture size constant for OBS and spend enough bits for a clean LAN picture.
async function tune() {
  const s = sender('video');
  if (!s) return;
  const p = s.getParameters();
  if (!p.encodings?.length) return;
  const [h, fps] = quality.split('p').map(Number);
  p.encodings[0].maxBitrate = (h >= 1080 ? 12e6 : 7e6) * (fps > 30 ? 1.5 : 1);
  p.encodings[0].maxFramerate = fps;
  p.encodings[0].networkPriority = p.encodings[0].priority = 'high';
  p.degradationPreference = 'maintain-resolution';
  try { await s.setParameters(p); } catch { delete p.degradationPreference; await s.setParameters(p).catch(() => {}); }
}

async function connect() {
  pc?.close();
  const me = pc = new RTCPeerConnection({ bundlePolicy: 'max-bundle' });
  const again = () => { if (me === pc && running) { pc = null; me.close(); retry(); } };
  status(L('Bağlanıyor…', 'Connecting…'));
  channel = me.createDataChannel('control');
  channel.onopen = () => { attempt = 0; status(''); tune(); update(); };
  channel.onmessage = e => command(JSON.parse(e.data));
  channel.onclose = again;
  me.onconnectionstatechange = () => {
    if (me.connectionState === 'failed') again();
    if (me.connectionState === 'disconnected') setTimeout(() => me.connectionState === 'disconnected' && again(), 2500);
  };
  try {
    const v = me.addTransceiver(video, { direction: 'sendonly' });
    me.addTransceiver(mic && audio ? audio : 'audio', { direction: 'sendonly' });
    const codecs = RTCRtpSender.getCapabilities?.('video')?.codecs;
    if (codecs && v.setCodecPreferences) {
      const rank = c => /h264/i.test(c.mimeType) ? 0 : /vp8/i.test(c.mimeType) ? 1 : 2;
      v.setCodecPreferences([...codecs].sort((a, b) => rank(a) - rank(b)));
    }
    await me.setLocalDescription(await me.createOffer());
    if (me.iceGatheringState !== 'complete') await new Promise(done => {
      me.addEventListener('icegatheringstatechange', () => me.iceGatheringState === 'complete' && done());
      setTimeout(done, 1500);
    });
    const r = await fetch('/api/connect', {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, signal: AbortSignal.timeout?.(12000),
      body: JSON.stringify({ id: store.id, name, key: store.key, token: store.token, sdp: me.localDescription.sdp }),
    });
    const a = await r.json();
    if (a.token) store.token = a.token;
    if (a.error === 'unpaired') { delete store.token; stop(L('Bilgisayardaki kodu yeniden okut.', 'Scan the code on your computer again.')); return; }
    if (a.error === 'full') { stop(L('Bilgisayarda en fazla 4 telefon bağlanabilir.', 'The computer already has 4 phones.')); return; }
    if (!a.sdp) throw Error(a.error);
    if (me === pc) await me.setRemoteDescription({ type: 'answer', sdp: a.sdp });
  } catch (e) { console.warn(e); again(); }
}

function retry() {
  status(L('Yeniden bağlanıyor…', 'Reconnecting…'));
  setTimeout(() => running && !pc && connect(), Math.min(500 * 2 ** attempt++, 4000));
}

async function command(m) {
  if (m.t === 'view') { view = m; draw(); return; }
  if (m.t === 'forget') { delete store.token; delete store.key; stop(L('Eşleşme silindi.', 'Pairing removed.')); return; }
  if (m.t !== 'set') return;
  try {
    if (m.k === 'lens' && lenses.some(l => l.id === m.v)) await openCamera(m.v);
    if (m.k === 'quality' && QUALITIES.includes(m.v)) { store.quality = quality = m.v; await openCamera(lens); }
    if (m.k === 'zoom' && zoom) { zoom[2] = m.v; await video.applyConstraints({ advanced: [{ zoom: m.v }] }); }
    if (m.k === 'light' && light) { light[2] = m.v; await video.applyConstraints({ advanced: [{ exposureCompensation: m.v }] }); }
    if (m.k === 'torch' && torch !== null) { await video.applyConstraints({ advanced: [{ torch: m.v }] }); torch = m.v; }
    if (m.k === 'mic') await setMic(m.v);
  } catch (e) { console.warn(e); if (m.k === 'lens' || m.k === 'quality') await restartCamera(); }
  if (m.k !== 'zoom' && m.k !== 'light') update(); else draw();
}

async function setMic(on) {
  if (on && !audio) audio = (await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: false, noiseSuppression: true, autoGainControl: true } })).getAudioTracks()[0];
  if (!on) { audio?.stop(); audio = null; }
  mic = on;
  await sender('audio')?.replaceTrack(audio);
}

function update() {
  draw();
  if (channel?.readyState === 'open') channel.send(JSON.stringify({ t: 'state', lenses, lens, zoom, light, torch, mic, quality, qualities: QUALITIES, battery: battery && Math.round(battery.level * 100), charging: battery?.charging, enc }));
}

function draw() {
  $('torch').hidden = torch === null;
  $('torch').className = torch ? 'on' : '';
  $('mic').className = mic ? 'on' : '';
  $('mirror').className = view.mirror ? 'on' : '';
  $('zoom').hidden = !zoom;
  if (zoom) [$('zoom').min, $('zoom').max, $('zoom').value] = zoom;
  $('lenses').replaceChildren(...(lenses.length > 1 ? lenses : []).map(l => {
    const b = document.createElement('button');
    b.textContent = l.label;
    b.className = l.id === lens ? 'on' : '';
    b.onclick = () => command({ t: 'set', k: 'lens', v: l.id });
    return b;
  }));
}

let battery = null;
navigator.getBattery?.().then(b => { battery = b; b.onlevelchange = b.onchargingchange = update; });

setInterval(async () => {
  if (pc?.connectionState !== 'connected') return;
  for (const s of (await pc.getStats()).values()) if (s.type === 'outbound-rtp' && s.kind === 'video') {
    const n = s.framesEncoded - (lastEnc?.framesEncoded ?? 0);
    if (lastEnc && n > 0) enc = Math.round((s.totalEncodeTime - lastEnc.totalEncodeTime) / n * 1000);
    lastEnc = s;
  }
  update();
}, 5000);

async function lockScreen() { try { wake = await navigator.wakeLock?.request('screen'); } catch { } }
document.addEventListener('visibilitychange', () => {
  if (!running || document.hidden) return;
  lockScreen();
  if (video?.readyState === 'ended' || video?.muted) restartCamera();
  if (!pc) connect();
});

async function start() {
  try { await openCamera(store.lens ?? ''); }
  catch (e) {
    try { await openCamera(''); }
    catch (e) {
      $('intro').textContent = e.name === 'NotAllowedError' ? L('Kamera izni gerekli. Tarayıcı ayarlarından izin verip yeniden dene.', 'Camera permission is needed. Allow it in the browser settings and try again.') : L('Kamera açılamadı: ', 'Could not open the camera: ') + e.message;
      return;
    }
  }
  running = true;
  $('start').hidden = true;
  $('controls').hidden = false;
  lockScreen();
  connect();
}

function stop(message) {
  running = false;
  if (channel?.readyState === 'open') channel.send('{"t":"bye"}');
  const old = pc;
  pc = null;
  setTimeout(() => old?.close(), 100);
  video?.stop(); audio?.stop(); audio = null; mic = false;
  wake?.release().catch(() => {});
  status('');
  $('start').hidden = false;
  $('controls').hidden = true;
  if (message) $('intro').textContent = message;
}

$('go').onclick = start;
$('stop').onclick = () => stop();
$('mic').onclick = () => command({ t: 'set', k: 'mic', v: !mic });
$('torch').onclick = () => command({ t: 'set', k: 'torch', v: !torch });
$('zoom').oninput = e => command({ t: 'set', k: 'zoom', v: +e.target.value });
$('zoom').onchange = update;
for (const t of ['rotate', 'mirror']) $(t).onclick = () => channel?.readyState === 'open' && channel.send(JSON.stringify({ t }));

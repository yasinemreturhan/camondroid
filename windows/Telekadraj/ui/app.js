'use strict';
const $ = id => document.getElementById(id);
const host = window.chrome.webview;
const send = m => host.postMessage(m);
const cams = new Map();     // slot -> camera
const memory = new Map();   // slot -> shared buffer
let selected = 0, adding = false;
let cable = null, cableIsDefault = false, cableState = '';   // virtual microphone for Meet, Zoom, Discord

host.addEventListener('sharedbufferreceived', e => {
  const { slot, slotBytes, slots } = e.additionalData;
  memory.set(slot, { buffer: e.getBuffer(), slotBytes, slots, free: [...Array(slots).keys()], audioAt: 0 });
});

host.addEventListener('message', ({ data: m }) => {
  if (m.t === 'free') memory.get(m.slot)?.free.push(m.i);
  else if (m.t === 'offer') accept(m).catch(e => { console.error(e); send({ t: 'answer', id: m.id, sdp: null }); drop(cams.get(m.slot), m.id); });
  else if (m.t === 'pairing') showPairing(m);
  else if (m.t === 'cable') { cableState = m.state; findCable(); renderPanel(); }
});

// ---- connection -------------------------------------------------------------------------------

async function accept(m) {
  const old = cams.get(m.slot);
  if (old) close(old);
  const pc = new RTCPeerConnection({ bundlePolicy: 'max-bundle' });
  const cam = { ...m, pc, state: old?.state ?? null, latency: old?.latency ?? 0, fps: 0, stream: new MediaStream(), speaker: new Audio(), copyMs: 2 };
  cam.tile = makeTile(cam);
  cams.set(m.slot, cam);

  pc.ontrack = ({ track, receiver }) => {
    // Show each frame as soon as it arrives instead of smoothing playback.
    if ('jitterBufferTarget' in receiver) receiver.jitterBufferTarget = 0;
    if ('playoutDelayHint' in receiver) receiver.playoutDelayHint = 0;
    cam.stream.addTrack(track);
    if (track.kind === 'video') { cam.receiver = receiver; pumpVideo(cam, track); }
    else { cam.speaker.srcObject = new MediaStream([track]); routeSound(cam); pumpAudio(cam, track); }
  };
  pc.ondatachannel = ({ channel }) => {
    cam.channel = channel;
    channel.onopen = () => tellView(cam);
    channel.onmessage = e => onPhone(cam, JSON.parse(e.data));
    channel.onclose = () => drop(cam);
  };
  pc.onconnectionstatechange = () => {
    if (pc.connectionState === 'failed') drop(cam);
    if (pc.connectionState === 'disconnected') setTimeout(() => pc.connectionState === 'disconnected' && drop(cam), 2000);
  };
  setTimeout(() => pc.connectionState !== 'connected' && drop(cam), 15000);

  await pc.setRemoteDescription({ type: 'offer', sdp: m.sdp });
  await pc.setLocalDescription(await pc.createAnswer());
  await gathered(pc);
  send({ t: 'answer', id: m.id, sdp: sharpStart(pc.localDescription.sdp) });
  if (!cams.has(selected)) selected = m.slot;
  adding = false;
  render();
}

const gathered = pc => pc.iceGatheringState === 'complete' ? Promise.resolve() : new Promise(done => {
  pc.addEventListener('icegatheringstatechange', () => pc.iceGatheringState === 'complete' && done());
  setTimeout(done, 1500);
});

// WebRTC normally starts at 300 kbit/s and looks blurry for several seconds; a LAN can start high.
function sharpStart(sdp) {
  const hint = 'x-google-start-bitrate=8000;x-google-min-bitrate=1500';
  const video = sdp.split(/(?=^m=)/m);
  return video.map(s => {
    if (!s.startsWith('m=video')) return s;
    for (const [, pt] of s.matchAll(/^a=rtpmap:(\d+) (?:H264|H265|VP8|VP9|AV1)\/90000\r?$/gm)) {
      const line = new RegExp(`^(a=fmtp:${pt} [^\\r\\n]*)`, 'm');
      s = line.test(s) ? s.replace(line, `$1;${hint}`) : s.replace(new RegExp(`^(a=rtpmap:${pt} [^\\r\\n]*)`, 'm'), `$1\r\na=fmtp:${pt} ${hint}`);
    }
    return s;
  }).join('');
}

function close(cam) {
  cam.closed = true;
  cam.pc.close();
  cam.speaker.pause();
  cam.speaker.srcObject = null;
  cam.tile.remove();
}

function drop(cam, id = cam?.id) {
  if (!cam || cam.closed || cam.id !== id) return;
  close(cam);
  cams.delete(cam.slot);
  send({ t: 'closed', slot: cam.slot, id: cam.id });
  if (selected === cam.slot) selected = cams.keys().next().value ?? 0;
  render();
}

// ---- media ------------------------------------------------------------------------------------

async function pumpVideo(cam, track) {
  const reader = new MediaStreamTrackProcessor({ track, maxBufferSize: 1 }).readable.getReader();
  while (!cam.closed) {
    const { value: frame, done } = await reader.read();
    if (done) break;
    const mem = memory.get(cam.slot);
    const i = cam.closed ? undefined : mem?.free.shift();
    if (i === undefined) { frame.close(); continue; }
    try {
      const began = performance.now();
      const { width: w, height: h } = frame.visibleRect;
      const f = ['NV12', 'I420'].includes(frame.format) ? frame.format : 'RGBA';
      const at = new Uint8Array(mem.buffer, i * mem.slotBytes, mem.slotBytes);
      if (f === 'RGBA') await frame.copyTo(at, { format: 'RGBA', layout: [{ offset: 0, stride: w * 4 }] });
      else await frame.copyTo(at, {
        layout: f === 'NV12' ? [{ offset: 0, stride: w }, { offset: w * h, stride: w }]
          : [{ offset: 0, stride: w }, { offset: w * h, stride: w / 2 }, { offset: w * h * 5 / 4, stride: w / 2 }],
      });
      const c = frame.colorSpace;
      const sent = frame.rotation || 0;
      if (cam.sent !== sent) { cam.sent = sent; fit(cam); }
      send({ t: 'frame', slot: cam.slot, i, f, w, h, r: angle(cam), m: cam.mirror, hd: c?.matrix === 'bt709', full: !!c?.fullRange && f !== 'RGBA' });
      cam.copyMs += (performance.now() - began - cam.copyMs) * .05;
    } catch (e) {
      mem.free.push(i);
      console.warn(e);
    }
    frame.close();
  }
}

async function pumpAudio(cam, track) {
  const reader = new MediaStreamTrackProcessor({ track }).readable.getReader();
  const RING = 65536;
  while (!cam.closed) {
    const { value: a, done } = await reader.read();
    if (done) break;
    const mem = memory.get(cam.slot);
    const n = a.numberOfFrames;
    if (mem && cam.state?.mic && a.sampleRate === 48000 && n * 4 <= RING) {
      if (mem.audioAt + n * 4 > RING) mem.audioAt = 0;
      a.copyTo(new Float32Array(mem.buffer, mem.slotBytes * mem.slots + mem.audioAt, n), { planeIndex: 0, format: 'f32-planar' });
      send({ t: 'audio', slot: cam.slot, o: mem.audioAt, n });
      mem.audioAt += n * 4;
    }
    a.close();
  }
}

// Other apps can only pick a microphone that Windows knows, so the phone's sound is played into a virtual cable.
async function routeSound(cam) {
  const out = cam.speaker, wanted = () => !cam.closed && cam.state?.mic && cable && out.srcObject;
  if (!wanted()) return out.pause();
  try {
    if (out.sinkId !== cable) await out.setSinkId(cable);
    if (wanted()) await out.play(); else out.pause();
  } catch (e) { if (e.name !== 'AbortError') console.warn('cable', e.message); }
}

async function findCable() {
  const outs = (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'audiooutput'), isCable = /CABLE Input/i;
  cable = outs.find(d => !['default', 'communications'].includes(d.deviceId) && isCable.test(d.label))?.deviceId ?? null;
  cableIsDefault = outs.some(d => d.deviceId === 'default' && isCable.test(d.label));
  for (const cam of cams.values()) routeSound(cam);
  renderPanel();
}
navigator.mediaDevices.addEventListener('devicechange', findCable);

setInterval(async () => {
  for (const cam of cams.values()) {
    let v, sound, rtt = 0;
    for (const s of (await cam.pc.getStats()).values()) {
      if (s.type === 'inbound-rtp' && s.kind === 'video') v = s;
      if (s.type === 'inbound-rtp' && s.kind === 'audio') sound = s;
      if (s.type === 'candidate-pair' && s.nominated) rtt = (s.currentRoundTripTime ?? 0) * 1000;
    }
    if (!v) continue;
    const p = cam.last;
    cam.last = v;
    cam.fps = Math.round(v.framesPerSecond ?? 0);
    const frames = v.framesDecoded - (p?.framesDecoded ?? v.framesDecoded);
    if (frames > 0) {
      const receive = (v.totalProcessingDelay - p.totalProcessingDelay) / frames * 1000;
      // One frame time covers sensor exposure and readout on the phone.
      const now = 1000 / Math.max(cam.fps, 15) + (cam.state?.enc ?? 10) + rtt / 2 + receive + cam.copyMs;
      cam.latency = cam.latency ? cam.latency * .8 + now * .2 : now;
    }
    reportDelay(cam, sound, rtt);
    cam.tile.badge.textContent = `${v.frameWidth ?? 0}×${v.frameHeight ?? 0} · ${cam.fps} fps · ≈${Math.round(cam.latency)} ms ${T.delay}`;
  }
}, 1000);

// The OBS plugin uses these to line sound up with the picture.
function reportDelay(cam, s, rtt) {
  const p = cam.lastSound;
  cam.lastSound = s;
  const n = s && p ? s.jitterBufferEmittedCount - p.jitterBufferEmittedCount : 0;
  if (n > 0) {
    // Microphone buffer and one 20 ms packet on the phone, the network, then the jitter buffer here.
    const now = 30 + rtt / 2 + (s.jitterBufferDelay - p.jitterBufferDelay) / n * 1000;
    cam.soundLatency = cam.soundLatency ? cam.soundLatency * .8 + now * .2 : now;
  }
  if (cam.latency) send({ t: 'delay', slot: cam.slot, video: Math.round(cam.latency), lag: Math.round(cam.soundLatency ? cam.soundLatency - cam.latency : 0) });
}

// ---- phone control ----------------------------------------------------------------------------

const say = (cam, m) => cam.channel?.readyState === 'open' && cam.channel.send(JSON.stringify(m));
const set = (cam, k, v) => { if (cam.state) { cam.state[k] = v; } if (k === 'mic') routeSound(cam); say(cam, { t: 'set', k, v }); };
const tellView = cam => say(cam, { t: 'view', rotation: cam.rotation, mirror: cam.mirror });

function onPhone(cam, m) {
  if (m.t === 'state') { cam.state = m; routeSound(cam); if (cam.slot === selected) renderPanel(); }
  else if (m.t === 'rotate') turn(cam);
  else if (m.t === 'mirror') changeView(cam, { mirror: !cam.mirror });
  else if (m.t === 'bye') drop(cam);
}

// Phones report how they are held; a locked picture ignores that and keeps one angle.
const angle = cam => cam.locked ?? ((cam.sent ?? 0) + cam.rotation) % 360;
const turn = cam => changeView(cam, { rotation: (cam.rotation + 90) % 360, locked: cam.locked == null ? null : (cam.locked + 90) % 360 });

function changeView(cam, change) {
  Object.assign(cam, change);
  send({ t: 'view', phone: cam.phone, rotation: cam.rotation, mirror: cam.mirror, locked: cam.locked ?? null });
  tellView(cam);
  fit(cam);
  renderPanel();
}

// ---- interface --------------------------------------------------------------------------------

function el(tag, props = {}, ...kids) {
  const e = Object.assign(document.createElement(tag), props);
  e.append(...kids);
  return e;
}

function makeTile(cam) {
  const video = el('video', { muted: true, autoplay: true, playsInline: true, srcObject: cam.stream });
  const badge = el('div', { className: 'badge', textContent: '…' });
  const tile = el('div', { className: 'tile' }, video, el('span', { textContent: `${cam.slot} · ${cam.name}` }));
  tile.badge = badge;
  tile.video = video;
  tile.onclick = () => { if (selected !== cam.slot) { selected = cam.slot; render(); } };
  new ResizeObserver(() => fit(cam)).observe(tile);
  return tile;
}

function fit(cam) {
  const { clientWidth: w, clientHeight: h } = cam.tile, r = (angle(cam) - (cam.sent ?? 0) + 360) % 360, side = r % 180 !== 0, s = cam.tile.video.style;
  s.width = (side ? h : w) + 'px';
  s.height = (side ? w : h) + 'px';
  s.transform = `translate(-50%,-50%) scaleX(${cam.mirror ? -1 : 1}) rotate(${r}deg)`;
}

function render() {
  const live = cams.size > 0 && !adding;
  $('pair').hidden = live;
  $('live').hidden = !live;
  $('addBtn').hidden = !live;
  $('backBtn').hidden = cams.size === 0;
  for (const cam of cams.values()) {
    const main = cam.slot === selected, parent = main ? $('view') : $('strip');
    if (cam.tile.parentElement !== parent) parent.append(cam.tile);
    if (main) cam.tile.append(cam.tile.badge); else cam.tile.badge.remove();
    cam.tile.video.play().catch(() => {});
    fit(cam);
  }
  renderPanel();
}

function group(label, ...kids) { return el('div', { className: 'group' }, el('label', {}, label), ...kids); }
function toggle(label, on, click) { const b = el('button', { textContent: label, className: on ? 'on' : '', onclick: click }); b.setAttribute('aria-pressed', !!on); return b; }

function slider(cam, label, k, [min, max, value], text) {
  const out = el('span', { textContent: text(value) });
  const r = el('input', { type: 'range', min, max, step: 'any', value });
  r.setAttribute('aria-label', label);
  r.oninput = () => { cam.state[k][2] = +r.value; out.textContent = text(+r.value); say(cam, { t: 'set', k, v: +r.value }); };
  return el('div', { className: 'group' }, el('label', {}, label, out), r);
}

function dropdown(label, items, value, change) {
  const s = el('select', { onchange: () => change(s.value) }, ...items.map(([v, text]) => el('option', { value: v, textContent: text, selected: v === value })));
  s.setAttribute('aria-label', label);
  return group(label, s);
}

function renderPanel() {
  const cam = cams.get(selected), panel = $('panel');
  if (!cam || panel.querySelector('input:active, select:focus')) return;
  const s = cam.state, battery = s?.battery != null ? ` · %${s.battery}${s.charging ? ' ⚡' : ''}` : '';
  panel.replaceChildren(el('div', {}, el('h2', { textContent: cam.name }), el('small', { textContent: `${T.camera} ${cam.slot}${battery}` }),
    ...(s?.hot ? [el('div', { className: 'warn', textContent: T.hot })] : [])));
  if (!s) return;
  if (s.lenses?.length > 1) panel.append(dropdown(T.lens, s.lenses.map(l => [l.id, l.label]), s.lens, v => set(cam, 'lens', v)));
  if (s.zoom) panel.append(slider(cam, T.zoom, 'zoom', s.zoom, v => v.toFixed(1) + '×'));
  if (s.light) panel.append(slider(cam, T.light, 'light', s.light, v => (v > 0 ? '+' : '') + v.toFixed(1)));
  panel.append(group(T.picture, el('div', { className: 'row' },
    el('button', { textContent: T.rotate, onclick: () => turn(cam) }),
    toggle(T.mirror, cam.mirror, () => changeView(cam, { mirror: !cam.mirror }))),
    toggle(T.lock, cam.locked != null, () => changeView(cam, { locked: cam.locked == null ? angle(cam) : null }))));
  const row = el('div', { className: 'row' });
  if (s.torch != null) row.append(toggle(T.torch, s.torch, () => { set(cam, 'torch', !s.torch); renderPanel(); }));
  row.append(toggle(T.mic, s.mic, () => { set(cam, 'mic', !s.mic); renderPanel(); }));
  panel.append(group(T.extras, row, ...(s.mic ? [soundHelp()] : [])));
  if (s.qualities?.length > 1) panel.append(dropdown(T.quality, s.qualities.map(q => [q, q.replace('p', 'p · ') + ' fps']), s.quality, v => set(cam, 'quality', v)));
  panel.append(el('button', { className: 'quiet', textContent: T.forget, onclick: () => {
    if (!confirm(T.forgetAsk)) return;
    say(cam, { t: 'forget' });
    send({ t: 'forget', phone: cam.phone });
    setTimeout(() => drop(cam), 200);
  } }));
}

// Shown while the phone microphone is on: which microphone to pick in a call, or how to get one.
function soundHelp() {
  const box = el('div', { className: 'note' }), say = text => box.append(el('p', { textContent: text }));
  if (cable) {
    say(T.micPick);
    if (cableIsDefault) { box.classList.add('warn'); say(T.micDefault); box.append(el('button', { textContent: T.soundSettings, onclick: () => send({ t: 'sound' }) })); }
  } else if (cableState === 'busy') say(T.micBusy);
  else {
    say(cableState === 'done' ? T.micRestart : cableState === 'failed' ? T.micFailed : T.micNone);
    if (cableState !== 'done') box.append(el('button', { textContent: T.micInstall, onclick: () => $('cableDlg').showModal() }));
  }
  return box;
}

function showPairing(m) {
  $('qr').hidden = !m.qr;
  $('noNet').hidden = !!m.qr;
  if (!m.qr) return;
  $('qr').src = m.qr;
  $('qr').dataset.url = m.url;
  $('network').replaceChildren(...m.addresses.map(a => el('option', { value: a.ip, textContent: `${a.label} (${a.ip})`, selected: a.ip === m.ip })));
}

$('network').onchange = e => send({ t: 'pairing', ip: e.target.value });
$('addBtn').onclick = () => { adding = true; send({ t: 'pairing', ip: $('network').value || null }); render(); };
$('backBtn').onclick = () => { adding = false; render(); };
$('cableDlg').onclose = () => { if ($('cableDlg').returnValue === 'go') send({ t: 'cable' }); $('cableDlg').returnValue = ''; };
$('obsBtn').onclick = () => $('obsDlg').showModal();
// The address can change while waiting for a phone (Wi-Fi joined, USB tethering switched on).
setInterval(() => { if (!$('pair').hidden && document.activeElement !== $('network')) send({ t: 'pairing', ip: $('network').value || null }); }, 3000);

render();
findCable();
send({ t: 'ready' });

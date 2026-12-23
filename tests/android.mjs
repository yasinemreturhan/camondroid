// Pairs the debug build on a connected emulator or phone and checks that its camera arrives.
import { execFileSync } from 'node:child_process';
import { join } from 'node:path';
import { probe, root, sleep, startApp, until } from './lib.mjs';
const adb = (...a) => execFileSync(join(process.env.LOCALAPPDATA, 'Android/Sdk/platform-tools/adb.exe'), a, { encoding: 'utf8', stdio: ['pipe', 'pipe', 'pipe'] });
const id = 'com.telekadraj.app';
const release = process.argv.includes('--release'); // needs an emulator image with adb root
const apk = join(root, `android/app/build/outputs/apk/${release ? 'release/app-release' : 'debug/app-debug'}.apk`);
const port = 45991, app = await startApp({ port });
let a = await app.launch(), failed = false;
const check = (what, ok, extra = '') => { console.log(ok ? 'ok  ' : 'FAIL', what, extra); failed ||= !ok; };
try {
  try { adb('uninstall', id); } catch {};
  adb('install', '-r', apk);
  adb('shell', 'pm clear ' + id);
  for (const p of ['CAMERA', 'POST_NOTIFICATIONS', 'RECORD_AUDIO']) adb('shell', `pm grant ${id} android.permission.${p}`);
  const h = new URLSearchParams(new URL(a.url).hash.slice(1));
  const pc = JSON.stringify({ name: 'PC', addresses: h.get('a'), port, fingerprint: h.get('f'), key: h.get('k') });
  const xml = `<?xml version='1.0' encoding='utf-8' standalone='yes' ?><map><string name="pc">${pc.replaceAll('"', '&quot;')}</string></map>`;
  const write = `mkdir -p shared_prefs; echo ${Buffer.from(xml).toString('base64')} | base64 -d > shared_prefs/telekadraj.xml`;
  if (release) { adb('root'); await sleep(2000); adb('wait-for-device'); adb('shell', `cd /data/data/${id} && ${write}; chown -R $(stat -c %u:%g .) shared_prefs; restorecon -R shared_prefs`); }
  else adb('shell', `run-as ${id} sh -c '${write}'`);
  adb('logcat', '-c');
  adb('shell', `am start -W -n ${id}/.MainActivity`);
  const tap = async text => {
    const [, x1, y1, x2, y2] = await until('button ' + text, async () => adb('shell', 'uiautomator dump /sdcard/u.xml >/dev/null; cat /sdcard/u.xml').match(new RegExp(`text="(?:${text})"[^>]*?bounds="\\[(\\d+),(\\d+)\\]\\[(\\d+),(\\d+)\\]"`)));
    adb('shell', `input tap ${(+x1 + +x2) / 2} ${(+y1 + +y2) / 2}`);
  };
  const cam = e => a.page.evaluate(`(() => { const c = [...cams.values()][0]; return c && (${e}); })()`);
  await tap('Start camera|Kamerayı başlat');
  await until('phone state', () => cam('c.state'));
  await sleep(5000);
  const p = await probe(1, 5);
  // A release build on an x86 emulator encodes through ARM translation and is several times slower.
  check('picture arrives', p.frames > (release ? 20 : 40), JSON.stringify({ fps: p.fps, w: p.w, h: p.h }));
  console.log('     state', JSON.stringify(await cam('c.state')), 'rotation', await cam('c.sent'), await cam('c.tile.badge.textContent'));
  await a.page.screenshot({ path: join(root, 'build/android-pc.png') });
  execFileSync('bash', ['-c', `"$LOCALAPPDATA/Android/Sdk/platform-tools/adb.exe" exec-out screencap -p > "${join(root, 'build/android.png').replaceAll('\\', '/')}"`]);
  await a.page.evaluate(() => set([...cams.values()][0], 'mic', true));
  await until('mic on', () => cam('c.state.mic'));
  await sleep(1000);
  check('microphone audio', (await probe(1, 2)).audioSamples > 70000);
  adb('shell', 'input keyevent 223');
  await sleep(3000);
  check('keeps streaming with screen off', (await probe(1, 3)).frames > (release ? 8 : 20));
  adb('shell', 'input keyevent 224; wm dismiss-keyguard');
  await a.quit();
  a = await app.launch();
  await until('reconnect after PC restart', () => cam('c.state'), 25000);
  check('reconnects by itself after PC restart', true);
  adb('shell', 'am force-stop ' + id);
  const killed = Date.now();
  await until('camera removed', () => a.page.evaluate(() => cams.size === 0), 15000);
  check('PC notices a killed phone app', true, `${((Date.now() - killed) / 1000).toFixed(1)} s`);
} catch (e) { check(e.message, false); } finally {
  if (failed) console.log(adb('logcat', '-d', '-t', '400').split('\n').filter(l => / Telekadraj|E AndroidRuntime/.test(l)).slice(-40).join('\n'));
  await a.quit(); app.cleanup();
}
process.exit(failed ? 1 : 0);

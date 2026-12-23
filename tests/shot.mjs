// Makes docs/app.png with a drawn scene instead of a real camera picture.
import { join } from 'node:path';
import { root, sleep, startApp, startPhone } from './lib.mjs';
const app = await startApp(), a = await app.launch(), phone = await startPhone(a.url);
await phone.connected();
await phone.page.evaluate(async () => {
  const cv = document.createElement('canvas'); cv.width = 1920; cv.height = 1080;
  const g = cv.getContext('2d'), t = cv.captureStream(0).getVideoTracks()[0];
  const box = (c, x, y, w, h, r = 0) => { g.fillStyle = c; g.beginPath(); g.roundRect(x, y, w, h, r); g.fill(); };
  const dot = (c, x, y, r) => { g.fillStyle = c; g.beginPath(); g.arc(x, y, r, 0, 7); g.fill(); };
  setInterval(() => {
    box('#35424f', 0, 0, 1920, 1080); box('#f2c48b', 1180, 120, 520, 520, 16); box('#f8ddb4', 1204, 144, 224, 472); box('#f8ddb4', 1452, 144, 224, 472); dot('#ff9a62', 1330, 420, 74);
    box('#6b4a3a', 0, 830, 1920, 250); box('#7c5745', 0, 830, 1920, 18);
    box('#d9694a', 250, 640, 190, 200, 24); for (const [x, y, r] of [[345, 470, 92], [255, 540, 74], [430, 545, 78], [345, 580, 80]]) dot('#4f8a62', x, y, r);
    dot('#e9b592', 860, 420, 130); box('#e9b592', 810, 500, 100, 120); box('#4d6f9e', 610, 590, 500, 260, 110); g.fillStyle = '#33241f'; g.beginPath(); g.arc(860, 395, 142, Math.PI, 0); g.fill();
    dot('#33241f', 812, 430, 11); dot('#33241f', 908, 430, 11); g.lineWidth = 8; g.strokeStyle = '#8a4b38'; g.beginPath(); g.arc(860, 462, 38, .3, 2.84); g.stroke();
    t.requestFrame();
  }, 33);
  await sender('video').replaceTrack(t);
  lenses = [{ id: 'back', label: 'Arka' }, { id: 'wide', label: 'Geniş açı' }]; zoom = [.6, 10, 1]; light = [-3, 3, 0]; torch = false;
  battery = { level: .84, charging: true }; update();
});
await a.page.evaluate(() => { cams.get(1).name = 'Telefonum'; renderPanel(); document.querySelector('.badge').style.visibility = 'hidden'; });
await sleep(3000);
await a.page.screenshot({ path: join(root, 'docs/app.png') });
await phone.close(); await a.quit(); app.cleanup(); process.exit(0);

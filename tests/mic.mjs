// Browser phone -> Telekadraj.exe -> virtual microphone -> recorded like Meet would. Needs the usbip-win2 driver.
import { spawnSync } from 'node:child_process';
import { startApp, startPhone, until } from './lib.mjs';
const app = await startApp(), a = await app.launch();
let phone, code = 1;
try {
  phone = await startPhone(a.url, '720p30');
  await phone.connected();
  await a.page.evaluate(() => set(cams.get(1), 'mic', true));
  if (await a.page.evaluate(() => micState) === 'none' && process.argv.includes('--install')) {
    await a.page.click('.note button');
    await a.page.click('#micDlg .primary');
    await until('driver setup', () => a.page.evaluate(() => !['none', 'busy'].includes(micState)), 120000);
    console.log('ok   driver installed from the app');
  }
  await until('microphone in Windows', () => a.page.evaluate(() => micState === 'ready'));
  code = spawnSync(process.argv[2], ['--app'], { stdio: 'inherit' }).status;
} catch (e) { console.log('FAIL', e.message); } finally { await phone?.close(); await a.quit(); app.cleanup(); }
process.exit(code);

import { spawn } from 'node:child_process';
import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';

const chrome = process.env.RHODEUS_CHROME
  ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const preview = new URL('./aquarium-preview.html', import.meta.url);
const output = new URL('../firmware/main/assets/', import.meta.url);
const profile = await mkdtemp(join(tmpdir(), 'rhodeus-art-'));
const browser = spawn(chrome, [
  '--headless', '--disable-gpu', '--no-first-run', '--allow-file-access-from-files',
  '--remote-debugging-port=0',
  `--user-data-dir=${profile}`, preview.href,
], { stdio: 'ignore' });

let socket;
try {
  let portInfo;
  for (let attempt = 0; !portInfo && attempt < 50; attempt += 1) {
    portInfo = await readFile(join(profile, 'DevToolsActivePort'), 'utf8').catch(() => null);
    if (!portInfo) await delay(100);
  }
  if (!portInfo) throw new Error('Could not start headless Chrome to render the preview.');

  const endpoint = `http://127.0.0.1:${portInfo.split('\n')[0]}/json/list`;
  let tab;
  for (let attempt = 0; !tab && attempt < 50; attempt += 1) {
    const tabs = await (await fetch(endpoint)).json();
    tab = tabs.find(candidate => candidate.url === preview.href);
    if (!tab) await delay(100);
  }
  if (!tab) throw new Error('Chrome did not open the aquarium preview.');
  socket = new WebSocket(tab.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });
  const result = await new Promise((resolve, reject) => {
    socket.addEventListener('message', ({ data }) => {
      const response = JSON.parse(data);
      if (response.id !== 1) return;
      if (response.error || response.result.exceptionDetails) reject(new Error(data));
      else resolve(response.result.result.value);
    });
    socket.send(JSON.stringify({
      id: 1,
      method: 'Runtime.evaluate',
      params: { expression: `(${renderArt})()`, awaitPromise: true, returnByValue: true },
    }));
  });
  await mkdir(output, { recursive: true });
  for (const [file, data] of Object.entries(result)) {
    const path = new URL(file, output);
    await writeFile(path, Buffer.from(data, 'base64'));
    console.log(fileURLToPath(path));
  }
} finally {
  socket?.close();
  browser.kill();
  await delay(200);
  await rm(profile, { recursive: true, force: true }).catch(() => {});
}

async function renderArt() {
  await fishSprite.decode();
  // Runs in the preview page to use the same illustration and palette.
  function bitmap(width, height, includeAlpha, draw) {
    const surface = document.createElement('canvas');
    surface.width = width;
    surface.height = height;
    const ctx = surface.getContext('2d');
    draw(ctx);
    const rgba = ctx.getImageData(0, 0, width, height).data;
    const pixels = width * height;
    const data = new Uint8Array(pixels * (includeAlpha ? 3 : 2));
    for (let pixel = 0; pixel < pixels; pixel += 1) {
      const offset = pixel * 4;
      const rgb565 = ((rgba[offset] >> 3) << 11)
        | ((rgba[offset + 1] >> 2) << 5)
        | (rgba[offset + 2] >> 3);
      data[pixel * 2] = rgb565 & 255;
      data[pixel * 2 + 1] = rgb565 >> 8;
      if (includeAlpha) data[pixels * 2 + pixel] = rgba[offset + 3];
    }
    return data;
  }

  function base64(frames) {
    let bytes = '';
    for (const frame of frames) {
      for (let offset = 0; offset < frame.length; offset += 4096) {
        bytes += String.fromCharCode(...frame.subarray(offset, offset + 4096));
      }
    }
    return btoa(bytes);
  }

  const ponds = Object.values(states).map(mode => bitmap(233, 233, false, ctx => {
    drawBackdrop(mode);
    ctx.drawImage(backdrop, 0, 0, 233, 233);
  }));
  const frames = [];
  for (const facing of [1, -1]) {
    for (const wave of [-.9, 0, .9]) {
      frames.push(bitmap(224, 122, true, ctx => {
        ctx.translate(facing === 1 ? 98 : 126, 64);
        ctx.scale(facing * .9, .9);
        drawFish(ctx, wave);
      }));
    }
  }
  return { 'ponds.rgb565': base64(ponds), 'fish.rgb565a8': base64(frames) };
}

import type { Browser, Locator } from '@playwright/test';
import jsQR from 'jsqr';

/**
 * What a QR code drawn on the page says, read as a phone's camera would: from its pixels. The
 * code is drawn again in a blank page, which has no content security policy to refuse the image,
 * with the colours the page gave it, and read there.
 */
export async function readQrCode(code: Locator, browser: Browser): Promise<string | null> {
  const drawn = await code.evaluate((svg) => {
    const copy = svg.cloneNode(true) as SVGSVGElement;
    let paper = '#ffffff';
    for (const part of ['paper', 'ink']) {
      const fill = getComputedStyle(svg.querySelector(`.${part}`)!).fill;
      copy.querySelector(`.${part}`)!.setAttribute('fill', fill);
      if (part === 'paper') paper = fill;
    }
    copy.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
    copy.setAttribute('width', '400');
    copy.setAttribute('height', '400');
    return { markup: copy.outerHTML, paper };
  });

  const context = await browser.newContext();
  try {
    const page = await context.newPage();
    const pixels = await page.evaluate(async ({ markup, paper }) => {
      const image = new Image();
      image.src = URL.createObjectURL(new Blob([markup], { type: 'image/svg+xml' }));
      await image.decode();
      // A margin of the paper's colour around it, the quiet zone a reader looks for.
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = 480;
      const context2d = canvas.getContext('2d')!;
      context2d.fillStyle = paper;
      context2d.fillRect(0, 0, 480, 480);
      context2d.drawImage(image, 40, 40, 400, 400);
      const data = context2d.getImageData(0, 0, 480, 480);
      return { width: data.width, height: data.height, data: Array.from(data.data) };
    }, drawn);
    return jsQR(Uint8ClampedArray.from(pixels.data), pixels.width, pixels.height)?.data ?? null;
  } finally {
    await context.close();
  }
}

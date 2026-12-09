import { Component, computed, input } from '@angular/core';
import { encode } from 'uqr';

/** The quiet zone around the code, in modules: four, as the standard asks. */
const QUIET_ZONE = 4;

/**
 * A QR code of `value`, for a phone held up to the screen. Drawn as one path, dark on light
 * whatever the theme: many readers cannot read it the other way round. Its name is `label`,
 * the words a screen reader says in its place. Sized by its host, square.
 */
@Component({
  selector: 'rs-qr-code',
  templateUrl: './qr-code.html',
  styleUrl: './qr-code.css',
})
export class QrCode {
  readonly value = input.required<string>();
  readonly label = input.required<string>();

  private readonly code = computed(() => encode(this.value(), { ecc: 'M', border: QUIET_ZONE }));

  protected readonly size = computed(() => this.code().size);

  /** Each run of dark modules of a row, as one rectangle of the path. */
  protected readonly path = computed(() => {
    const rows = this.code().data;
    let path = '';
    rows.forEach((row, y) => {
      let x = 0;
      while (x < row.length) {
        if (!row[x]) {
          x++;
          continue;
        }
        const start = x;
        while (x < row.length && row[x]) x++;
        path += `M${start} ${y}h${x - start}v1h${start - x}z`;
      }
    });
    return path;
  });
}

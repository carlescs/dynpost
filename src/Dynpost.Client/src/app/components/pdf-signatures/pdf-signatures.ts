import { Component, inject, input } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import { faCircleInfo } from '@fortawesome/free-solid-svg-icons';
import { DateFormatStore } from '../../services/date-format-store';
import type { PdfSignature } from '../pdf-viewer/pdf-signature';

/** Lists a PDF's digital signatures as the file describes them, saying they aren't verified. */
@Component({
  selector: 'app-pdf-signatures',
  imports: [FaIconComponent],
  host: {
    class: 'block overflow-auto border-b border-slate-200 bg-white px-4 py-3 text-xs',
    role: 'region',
    'aria-label': 'Digital signatures',
  },
  templateUrl: './pdf-signatures.html',
})
export class PdfSignatures {
  readonly signatures = input.required<PdfSignature[]>();

  protected readonly dates = inject(DateFormatStore);
  protected readonly faCircleInfo = faCircleInfo;

  /** What of the file the signature applies to. */
  protected coverage(signature: PdfSignature): string {
    if (signature.coversWholeDocument) return 'The whole document';
    const updates = signature.laterUpdates;
    if (updates === 0) return 'Part of the document';
    const times = updates === 1 ? 'once' : `${updates} times`;
    return `An earlier version: the file was updated ${times} after this signature`;
  }
}

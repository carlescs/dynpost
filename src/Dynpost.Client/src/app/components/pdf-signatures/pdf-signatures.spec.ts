import { TestBed } from '@angular/core/testing';
import { Bridge } from '../../services/bridge';
import { testDateTime, useTestDateFormat } from '../../testing/date-format';
import type { PdfSignature } from '../pdf-viewer/pdf-signature';
import { PdfSignatures } from './pdf-signatures';

const SIGNATURE: PdfSignature = {
  id: 'a',
  fieldName: 'Signature1',
  signerName: 'Ada Lovelace',
  reason: 'Approval',
  location: null,
  contactInfo: null,
  signedAt: new Date('2026-12-11T14:05:09Z'),
  format: 'ETSI.CAdES.detached',
  coversWholeDocument: true,
  laterUpdates: 0,
};

describe('PdfSignatures', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [{ provide: Bridge, useValue: {} }] });
    useTestDateFormat();
  });

  async function render(...signatures: PdfSignature[]) {
    const fixture = TestBed.createComponent(PdfSignatures);
    fixture.componentRef.setInput('signatures', signatures);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows what the file states, with the date in the system format, as not verified', async () => {
    const host = await render(SIGNATURE);
    expect(host.textContent).toContain('Not verified');
    expect(host.textContent).toContain('Ada Lovelace');
    expect(host.textContent).toContain('Approval');
    expect(host.textContent).toContain(testDateTime('2026-12-11T14:05:09Z'));
    expect(host.textContent).toContain('The whole document');
    expect(host.textContent).not.toContain('Location');
  });

  it('says when the signer is not named', async () => {
    const host = await render({ ...SIGNATURE, signerName: null });
    expect(host.querySelector('h3')!.textContent).toContain('Signer not named in the file');
  });

  it('says when a signature does not cover the whole file', async () => {
    const partial = { ...SIGNATURE, coversWholeDocument: false };
    const host = await render(
      { ...partial, laterUpdates: 1 },
      { ...partial, id: 'b', laterUpdates: 3 },
      { ...partial, id: 'c' },
    );
    const items = [...host.querySelectorAll('[data-signature]')].map((e) => e.textContent);
    expect(items[0]).toContain('updated once after');
    expect(items[1]).toContain('updated 3 times after');
    expect(items[2]).toContain('Part of the document');
  });
});

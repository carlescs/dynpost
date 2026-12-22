import { readSignatures } from './pdf-signature';

const RAW = {
  id: '5R:0-10-20-30',
  fieldName: 'Signature1',
  signerName: ' Ada Lovelace ',
  reason: '',
  location: null,
  contactInfo: null,
  signingTime: 'D:20261211140509Z',
  subFilter: 'ETSI.CAdES.detached',
  coversWholeDocument: true,
  modificationsAfterSignature: 0,
};

describe('readSignatures', () => {
  const date = new Date('2026-12-11T14:05:09Z');
  const pdfjs = { PDFDateString: { toDateObject: vi.fn(() => date) } };
  const read = (signatures: object[] | null) =>
    readSignatures(pdfjs as never, { getSignatures: () => Promise.resolve(signatures) });

  it('finds none in an unsigned document', async () => {
    expect(await read(null)).toEqual([]);
  });

  it('maps what the file states, leaving blank values out', async () => {
    expect(await read([RAW])).toEqual([
      {
        id: '5R:0-10-20-30',
        fieldName: 'Signature1',
        signerName: 'Ada Lovelace',
        reason: null,
        location: null,
        contactInfo: null,
        signedAt: date,
        format: 'ETSI.CAdES.detached',
        coversWholeDocument: true,
        laterUpdates: 0,
      },
    ]);
    expect(pdfjs.PDFDateString.toDateObject).toHaveBeenCalledWith('D:20261211140509Z');
  });

  it('lists the oldest signature first', async () => {
    const signatures = await read([
      { ...RAW, id: 'second' },
      { ...RAW, id: 'first', coversWholeDocument: false, modificationsAfterSignature: 1 },
    ]);
    expect(signatures.map((s) => s.id)).toEqual(['first', 'second']);
    expect(signatures[0].laterUpdates).toBe(1);
  });
});

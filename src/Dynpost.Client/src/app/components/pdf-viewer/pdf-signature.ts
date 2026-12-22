import type { PDFDocumentProxy } from 'pdfjs-dist';
import type { PdfJs } from './pdf-loader';

/**
 * A digital signature found in a PDF, as the file describes it. Nothing here has been verified:
 * neither the signed content nor the signer's certificate.
 */
export interface PdfSignature {
  id: string;
  /** The form field that holds the signature. */
  fieldName: string;
  /** The signer's name, when the file states it (many only have it in the certificate). */
  signerName: string | null;
  reason: string | null;
  location: string | null;
  contactInfo: string | null;
  /** The date the signer's computer claimed, or `null` when missing or malformed. */
  signedAt: Date | null;
  /** The signature's format, such as `ETSI.CAdES.detached`. */
  format: string | null;
  coversWholeDocument: boolean;
  /** How many times the file was updated after this signature (a later signature is one). */
  laterUpdates: number;
}

/** What pdf.js reports for each signature; its own types only say `object`. */
interface RawSignature {
  id: string;
  fieldName: string;
  signerName: string | null;
  reason: string | null;
  location: string | null;
  contactInfo: string | null;
  signingTime: string | null;
  subFilter: string | null;
  coversWholeDocument: boolean;
  modificationsAfterSignature: number;
}

/** Reads the signatures of a PDF, oldest first (empty when it isn't signed). */
export async function readSignatures(
  pdfjs: Pick<PdfJs, 'PDFDateString'>,
  document: Pick<PDFDocumentProxy, 'getSignatures'>,
): Promise<PdfSignature[]> {
  const found = ((await document.getSignatures()) ?? []) as RawSignature[];
  // pdf.js lists the most recent first.
  return [...found].reverse().map((raw) => ({
    id: raw.id,
    fieldName: raw.fieldName,
    signerName: raw.signerName?.trim() || null,
    reason: raw.reason?.trim() || null,
    location: raw.location?.trim() || null,
    contactInfo: raw.contactInfo?.trim() || null,
    signedAt: raw.signingTime ? pdfjs.PDFDateString.toDateObject(raw.signingTime) : null,
    format: raw.subFilter,
    coversWholeDocument: raw.coversWholeDocument,
    laterUpdates: raw.modificationsAfterSignature,
  }));
}

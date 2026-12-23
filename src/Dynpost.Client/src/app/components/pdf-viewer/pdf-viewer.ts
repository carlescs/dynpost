import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  untracked,
  viewChild,
  ViewEncapsulation,
} from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import {
  faCircleExclamation,
  faDownLeftAndUpRightToCenter,
  faExpand,
  faFileSignature,
  faLeftRight,
  faMagnifyingGlassMinus,
  faMagnifyingGlassPlus,
  faSpinner,
  faUpRightAndDownLeftFromCenter,
} from '@fortawesome/free-solid-svg-icons';
import type { PDFDocumentProxy, PDFPageProxy, RenderTask } from 'pdfjs-dist';
import { PdfSignatures } from '../pdf-signatures/pdf-signatures';
import { loadPdfJs, pdfAssetUrls, type PdfJs } from './pdf-loader';
import { readSignatures, type PdfSignature } from './pdf-signature';

/** Zoom steps, as a fraction of the page's natural size (72 dpi = 96 CSS px at 100%). */
const ZOOM_STEPS = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4];
/** Space around the pages inside the scroll area, in CSS px (matches `p-4`). */
const GUTTER = 16;
/** Most pixels one page canvas may hold (WebKit's canvas area limit), and the longest side. */
const MAX_CANVAS_PIXELS = 16_777_216;
const MAX_CANVAS_SIDE = 8192;
/** Ctrl+wheel distance, in CSS px, that moves the zoom one step (about one mouse wheel notch). */
const WHEEL_STEP = 100;

type Zoom = number | 'page' | 'width';

interface PageSlot {
  page: PDFPageProxy;
  element: HTMLElement;
  rendered: boolean;
  task?: RenderTask;
  cancelText?: () => void;
}

/**
 * Renders a PDF with pdf.js: one canvas per page, drawn when it scrolls into view, with a text
 * layer on top so text can be selected and copied. Shows pages at 100% by default. It can be
 * maximized to fill the whole window (Escape restores it). Ctrl+wheel (or a trackpad pinch) over
 * it zooms the PDF rather than the whole window. A signed PDF gets a toolbar button that lists its
 * signatures.
 */
@Component({
  selector: 'app-pdf-viewer',
  imports: [FaIconComponent, PdfSignatures],
  // The pages are created imperatively, so their styles can't be encapsulated.
  encapsulation: ViewEncapsulation.None,
  host: {
    // An opaque background, so that maximized it hides what is beneath.
    class: 'flex min-h-0 flex-1 flex-col bg-white',
    '[class.pdf-viewer-maximized]': 'maximized()',
    '(document:keydown.escape)': 'maximized.set(false)',
  },
  styleUrl: './pdf-viewer.scss',
  templateUrl: './pdf-viewer.html',
})
export class PdfViewer {
  /** The PDF file's bytes. */
  readonly data = input.required<Uint8Array<ArrayBuffer>>();

  protected readonly zoom = signal<Zoom>(1);
  /** Whether the viewer fills the whole window instead of its place in the page. */
  protected readonly maximized = signal(false);
  protected readonly document = signal<PDFDocumentProxy | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly pageCount = computed(() => this.document()?.numPages ?? 0);
  /** The document's digital signatures, as the file describes them (they aren't verified). */
  protected readonly signatures = signal<PdfSignature[]>([]);
  protected readonly signaturesOpen = signal(false);
  /** The scale the pages are drawn at, resolved from `zoom`. */
  protected readonly scale = signal(1);
  protected readonly percent = computed(() => `${Math.round(this.scale() * 100)}%`);

  protected readonly zoomSteps = ZOOM_STEPS;
  protected readonly faMagnifyingGlassMinus = faMagnifyingGlassMinus;
  protected readonly faMagnifyingGlassPlus = faMagnifyingGlassPlus;
  protected readonly faLeftRight = faLeftRight;
  protected readonly faExpand = faExpand;
  protected readonly faFileSignature = faFileSignature;
  protected readonly faSpinner = faSpinner;
  protected readonly faMaximize = faUpRightAndDownLeftFromCenter;
  protected readonly faRestore = faDownLeftAndUpRightToCenter;
  protected readonly faCircleExclamation = faCircleExclamation;

  private readonly destroyRef = inject(DestroyRef);
  private readonly scroller = viewChild.required<ElementRef<HTMLElement>>('scroller');
  /** The scroll area's inner width, updated as it resizes. */
  private readonly width = signal(0);
  /** The scroll area's inner height, updated as it resizes. */
  private readonly height = signal(0);
  private pdfjs: PdfJs | null = null;
  private slots: PageSlot[] = [];
  private observer: IntersectionObserver | null = null;
  /** Ctrl+wheel distance not yet turned into a zoom step. */
  private wheelDelta = 0;

  constructor() {
    // The webview zooms the whole window on Ctrl+wheel unless the event is cancelled, so the
    // listener is explicitly not passive.
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const onWheel = (event: WheelEvent) => this.wheel(event);
    host.addEventListener('wheel', onWheel, { passive: false });
    this.destroyRef.onDestroy(() => host.removeEventListener('wheel', onWheel));

    afterNextRender(() => {
      const element = this.scroller().nativeElement;
      const resize = new ResizeObserver(() => {
        this.width.set(element.clientWidth);
        this.height.set(element.clientHeight);
      });
      resize.observe(element);
      this.destroyRef.onDestroy(() => resize.disconnect());
    });

    // Loads the document whenever the bytes change; the cleanup destroys it (on change or when
    // the viewer is destroyed), which also stops pending page renders.
    effect((onCleanup) => {
      const data = this.data();
      let cancelled = false;
      let destroy: (() => void) | null = null;
      this.document.set(null);
      this.error.set(null);
      onCleanup(() => {
        cancelled = true;
        destroy?.();
      });

      void (async () => {
        try {
          this.pdfjs ??= await loadPdfJs();
          const pdfjs = this.pdfjs;
          if (cancelled) return;
          // pdf.js takes ownership of the buffer it is given, so it gets a copy.
          const task = pdfjs.getDocument({ data: data.slice(), ...pdfAssetUrls() });
          destroy = () => void task.destroy();
          const document = await task.promise;
          if (!cancelled) this.document.set(document);
        } catch (e) {
          if (!cancelled) this.error.set(describeError(this.pdfjs, e));
        }
      })();
    });

    // Looks for signatures once the document is open; the pages don't wait for them.
    effect((onCleanup) => {
      const document = this.document();
      const pdfjs = this.pdfjs;
      this.signatures.set([]);
      this.signaturesOpen.set(false);
      if (!document || !pdfjs) return;
      let cancelled = false;
      onCleanup(() => (cancelled = true));
      readSignatures(pdfjs, document).then(
        (signatures) => {
          if (!cancelled) this.signatures.set(signatures);
        },
        (e: unknown) => {
          if (!cancelled) console.warn("Could not read the PDF's signatures", e);
        },
      );
    });

    // Lays the pages out again when the document, the zoom or fit dimensions change.
    effect((onCleanup) => {
      const document = this.document();
      const zoom = this.zoom();
      const width = zoom === 'width' || zoom === 'page' ? this.width() : 0;
      const height = zoom === 'page' ? this.height() : 0;
      if (!document) return;
      if ((zoom === 'width' || zoom === 'page') && width === 0) return;
      if (zoom === 'page' && height === 0) return;
      let cancelled = false;
      onCleanup(() => {
        cancelled = true;
        this.clearPages();
      });
      void untracked(async () => {
        try {
          const pages = await Promise.all(
            Array.from({ length: document.numPages }, (_, i) => document.getPage(i + 1)),
          );
          if (cancelled) return;
          this.layout(pages, zoom, width, height);
        } catch (e) {
          if (!cancelled) this.error.set(describeError(this.pdfjs, e));
        }
      });
    });
  }

  protected zoomBy(direction: 1 | -1): void {
    const current = this.scale();
    const next =
      direction > 0
        ? ZOOM_STEPS.find((step) => step > current + 0.001)
        : [...ZOOM_STEPS].reverse().find((step) => step < current - 0.001);
    if (next) this.zoom.set(next);
  }

  /** Zooms the PDF one step per mouse wheel notch while Ctrl (or Cmd) is held. */
  private wheel(event: WheelEvent): void {
    if (!event.ctrlKey && !event.metaKey) {
      this.wheelDelta = 0;
      return;
    }
    event.preventDefault();
    let unit = 1;
    if (event.deltaMode === WheelEvent.DOM_DELTA_LINE) unit = 40;
    else if (event.deltaMode === WheelEvent.DOM_DELTA_PAGE) unit = 800;
    // Trackpads send many small deltas: they add up to a step rather than each making one.
    this.wheelDelta += event.deltaY * unit;
    if (Math.abs(this.wheelDelta) < WHEEL_STEP) return;
    const direction = this.wheelDelta < 0 ? 1 : -1;
    this.wheelDelta = 0;
    if (this.document()) this.zoomBy(direction);
  }

  /** Creates an empty, correctly sized box per page and draws each one as it comes into view. */
  private layout(pages: PDFPageProxy[], zoom: Zoom, width: number, height: number): void {
    const container = this.scroller().nativeElement;
    const viewports = pages.map((page) => page.getViewport({ scale: 1 }));
    // Fit modes use the largest page so that every page stays within the scroller.
    const widest = Math.max(...viewports.map((viewport) => viewport.width));
    const tallest = Math.max(...viewports.map((viewport) => viewport.height));
    const fitWidth = (width - 2 * GUTTER) / widest;
    const fitHeight = (height - 2 * GUTTER) / tallest;
    let scale: number;
    if (zoom === 'width') scale = Math.max(0.1, fitWidth);
    else if (zoom === 'page') scale = Math.max(0.1, Math.min(fitWidth, fitHeight));
    else scale = zoom;
    this.scale.set(scale);

    this.observer = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          const slot = this.slots.find((s) => s.element === entry.target);
          if (!slot) continue;
          if (entry.isIntersecting && !slot.rendered) this.renderPage(slot, scale);
          // Pages far out of view are released, so only a few canvases are held at a time.
          else if (!entry.isIntersecting && slot.rendered) this.releasePage(slot);
        }
      },
      // Draws pages a little before they scroll into view, and keeps them a little after.
      { root: container, rootMargin: '50% 0px' },
    );

    for (const page of pages) {
      const viewport = page.getViewport({ scale });
      const element = document.createElement('div');
      element.className = 'pdf-page';
      element.style.width = `${Math.floor(viewport.width)}px`;
      element.style.height = `${Math.floor(viewport.height)}px`;
      element.style.setProperty('--total-scale-factor', String(scale * viewport.userUnit));
      element.setAttribute('aria-label', `Page ${page.pageNumber}`);
      container.appendChild(element);
      this.slots.push({ page, element, rendered: false });
      this.observer.observe(element);
    }
  }

  private renderPage(slot: PageSlot, scale: number): void {
    const pdfjs = this.pdfjs;
    if (!pdfjs) return;
    slot.rendered = true;
    const viewport = slot.page.getViewport({ scale });
    // Draws at the screen's pixel density so text stays sharp, capped by the canvas size limits
    // (in both directions, so very tall or wide pages still render) to keep memory in check.
    const width = Math.max(viewport.width, 1);
    const height = Math.max(viewport.height, 1);
    const ratio = Math.min(
      window.devicePixelRatio || 1,
      3,
      Math.sqrt(MAX_CANVAS_PIXELS / (width * height)),
      MAX_CANVAS_SIDE / width,
      MAX_CANVAS_SIDE / height,
    );
    const canvas = document.createElement('canvas');
    canvas.width = Math.floor(viewport.width * ratio);
    canvas.height = Math.floor(viewport.height * ratio);
    slot.element.appendChild(canvas);

    slot.task = slot.page.render({
      canvas,
      viewport,
      transform: ratio === 1 ? undefined : [ratio, 0, 0, ratio, 0, 0],
    });
    slot.task.promise.catch((e: unknown) => {
      if (!(e instanceof pdfjs.RenderingCancelledException)) console.error(e);
    });

    const textDiv = document.createElement('div');
    textDiv.className = 'textLayer';
    slot.element.appendChild(textDiv);
    const textLayer = new pdfjs.TextLayer({
      textContentSource: slot.page.streamTextContent(),
      container: textDiv,
      viewport,
    });
    slot.cancelText = () => textLayer.cancel();
    textLayer.render().catch(() => {
      // Text selection is a nicety: the page is still shown without it.
    });
  }

  /** Drops a page's canvas and text layer; it is drawn again when it scrolls back into view. */
  private releasePage(slot: PageSlot): void {
    slot.task?.cancel();
    slot.cancelText?.();
    slot.task = undefined;
    slot.cancelText = undefined;
    for (const canvas of slot.element.querySelectorAll('canvas')) {
      // Zero-sized canvases let the webview free their buffers right away.
      canvas.width = 0;
      canvas.height = 0;
    }
    slot.element.replaceChildren();
    slot.rendered = false;
  }

  private clearPages(): void {
    this.observer?.disconnect();
    this.observer = null;
    for (const slot of this.slots) {
      slot.task?.cancel();
      slot.cancelText?.();
      try {
        slot.page.cleanup();
      } catch {
        // Fails harmlessly when the document was already destroyed.
      }
      slot.element.remove();
    }
    this.slots = [];
  }
}

function describeError(pdfjs: PdfJs | null, e: unknown): string {
  if (pdfjs && e instanceof pdfjs.PasswordException) {
    return 'The PDF is password-protected and cannot be previewed.';
  }
  const message = e instanceof Error ? e.message : String(e);
  return `The PDF could not be shown: ${message}`;
}

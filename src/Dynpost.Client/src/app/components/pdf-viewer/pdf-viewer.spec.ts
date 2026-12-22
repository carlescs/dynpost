import { TestBed } from '@angular/core/testing';
import { PdfViewer } from './pdf-viewer';

// The bytes aren't a valid PDF: these tests only cover the toolbar.
describe('PdfViewer', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'ResizeObserver',
      class {
        observe() {}
        disconnect() {}
      },
    );
  });

  afterEach(() => vi.unstubAllGlobals());

  async function create() {
    const fixture = TestBed.createComponent(PdfViewer);
    fixture.componentRef.setInput('data', new Uint8Array([0x25, 0x50, 0x44, 0x46]));
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture;
  }

  it('shows pages at 100% by default', async () => {
    const fixture = await create();
    const host = fixture.nativeElement as HTMLElement;
    const actual = host.querySelector('[aria-label="100% zoom"]') as HTMLButtonElement;
    const width = host.querySelector('[aria-label="Fit to width"]') as HTMLButtonElement;
    expect(actual.getAttribute('aria-pressed')).toBe('true');
    expect(width.getAttribute('aria-pressed')).toBe('false');
  });

  it('maximizes to fill the window and restores with the button or Escape', async () => {
    const fixture = await create();
    const host = fixture.nativeElement as HTMLElement;
    const button = host.querySelector('[data-pdf-maximize]') as HTMLButtonElement;
    expect(host.classList).not.toContain('pdf-viewer-maximized');

    button.click();
    fixture.detectChanges();
    expect(host.classList).toContain('pdf-viewer-maximized');
    expect(button.getAttribute('aria-label')).toBe('Restore');

    button.click();
    fixture.detectChanges();
    expect(host.classList).not.toContain('pdf-viewer-maximized');

    button.click();
    fixture.detectChanges();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(host.classList).not.toContain('pdf-viewer-maximized');
  });

  it('zooms only the PDF on Ctrl+wheel', async () => {
    const fixture = await create();
    const host = fixture.nativeElement as HTMLElement;
    const wheel = (init: WheelEventInit) => {
      const event = new WheelEvent('wheel', { bubbles: true, cancelable: true, ...init });
      host.querySelector('[aria-label="PDF document"]')!.dispatchEvent(event);
      return event;
    };

    expect(wheel({ deltaY: -100 }).defaultPrevented).toBe(false);
    expect(wheel({ deltaY: -100, ctrlKey: true }).defaultPrevented).toBe(true);
  });

  it('lists the signatures from the toolbar only when the PDF is signed', async () => {
    const fixture = await create();
    const host = fixture.nativeElement as HTMLElement;
    const button = () => host.querySelector<HTMLButtonElement>('[data-pdf-signatures]');
    expect(button()).toBeNull();

    fixture.componentInstance['signatures'].set([
      {
        id: 'a',
        fieldName: 'Signature1',
        signerName: 'Ada Lovelace',
        reason: null,
        location: null,
        contactInfo: null,
        signedAt: null,
        format: null,
        coversWholeDocument: true,
        laterUpdates: 0,
      },
    ]);
    fixture.detectChanges();
    expect(button()!.textContent).toContain('1 signature');
    expect(host.querySelector('app-pdf-signatures')).toBeNull();

    button()!.click();
    fixture.detectChanges();
    expect(button()!.getAttribute('aria-expanded')).toBe('true');
    expect(host.querySelector('app-pdf-signatures')!.textContent).toContain('Ada Lovelace');
  });
});

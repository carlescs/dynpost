import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { RunResultDto } from '../../../../models/messages';
import { Bridge } from '../../../../services/bridge';
import { RunPlanDraft, RunStore } from '../../../../services/run-store';
import { RunEditor } from './run-editor';

describe('RunEditor', () => {
  function create(run: RunResultDto | null = null, scheduled = false) {
    const draft: RunPlanDraft = {
      key: 'run:a.run.yaml',
      path: 'a.run.yaml',
      yaml: 'name: A\n',
      savedYaml: 'name: A\n',
      error: null,
      run,
      history: [],
      comparison: null,
      saving: false,
      starting: false,
      confirmation: null,
      failure: null,
    };
    TestBed.configureTestingModule({
      providers: [
        {
          provide: RunStore,
          useValue: {
            plans: signal([{ path: 'a.run.yaml', name: 'A', error: null, scheduled }]),
            nameOf: () => 'A',
            refresh: vi.fn().mockResolvedValue(undefined),
          },
        },
        { provide: Bridge, useValue: { send: vi.fn().mockReturnValue(new Promise(() => {})) } },
      ],
    });
    const fixture = TestBed.createComponent(RunEditor);
    fixture.componentRef.setInput('draft', draft);
    fixture.detectChanges();
    return fixture;
  }
  const zones = (element: HTMLElement) =>
    [...element.querySelectorAll<HTMLElement>('[data-zone]')].map((zone) => zone.dataset['zone']);

  it('shows whether the plan runs on a schedule', () => {
    const button = (fixture: ReturnType<typeof create>) =>
      [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].find((b) =>
        /Schedule/.test(b.textContent ?? ''),
      )!;

    expect(button(create()).textContent?.trim()).toBe('Schedule');
    TestBed.resetTestingModule();
    expect(button(create(null, true)).textContent?.trim()).toBe('Scheduled');
  });

  it('maximizes either zone to the full width and restores it', () => {
    const fixture = create();
    const element = fixture.nativeElement as HTMLElement;
    expect(zones(element)).toEqual(['plan', 'results']);

    (element.querySelector('[data-maximize="results"]') as HTMLElement).click();
    fixture.detectChanges();
    expect(zones(element)).toEqual(['results']);
    expect(element.querySelector('[data-maximize="results"]')!.getAttribute('title')).toBe(
      'Restore',
    );

    (element.querySelector('[data-maximize="results"]') as HTMLElement).click();
    fixture.detectChanges();
    expect(zones(element)).toEqual(['plan', 'results']);

    (element.querySelector('[data-maximize="plan"]') as HTMLElement).click();
    fixture.detectChanges();
    expect(zones(element)).toEqual(['plan']);
  });

  it('switches the results between the dashboard and the requests table', () => {
    const fixture = create();
    const element = fixture.nativeElement as HTMLElement;
    const tab = (view: string) => element.querySelector(`[data-view="${view}"]`)!;
    expect(tab('dashboard').getAttribute('aria-selected')).toBe('true');

    (tab('requests') as HTMLElement).click();
    fixture.detectChanges();

    expect(tab('requests').getAttribute('aria-selected')).toBe('true');
    expect(tab('dashboard').getAttribute('aria-selected')).toBe('false');
  });
});

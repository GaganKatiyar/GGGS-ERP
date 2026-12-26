import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { HelpdeskApi } from '@gggs/shared/experience';
import { RaisePanel } from './raise-panel';

// Only the token is needed; the real library brings stylesheets the test build does not compile.
vi.mock('@gggs/shared/experience', () => ({ HelpdeskApi: class {} }));

const api = {
  people: () => Promise.resolve([]),
  raiseContext: () => new Promise<never>(() => undefined),
  categories: () => Promise.resolve([{ id: 'it', name: 'IT', isActive: true, requestTypes: [] }]),
};

describe('RaisePanel', () => {
  /**
   * The browser applies a select's value before the options in a loop exist, and falls back to the
   * first one. The form then showed Low and saved Medium.
   */
  it('shows the priority it will save', async () => {
    TestBed.configureTestingModule({ providers: [{ provide: HelpdeskApi, useValue: api }] });
    const fixture = TestBed.createComponent(RaisePanel);
    fixture.componentRef.setInput('visible', true);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const label = [...document.querySelectorAll('label')].find((item) => item.textContent?.trim().startsWith('Priority'));
    const select = label?.querySelector('select');
    expect(select?.options.length).toBe(4);
    expect(select?.value).toBe('Medium');
  });
});

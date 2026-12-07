import { DOCUMENT } from '@angular/common';
import { Injectable, computed, inject, signal } from '@angular/core';
import type { OrganisationBranding, OrganisationContext } from '@gggs/shared/models';

/**
 * The organisation this installation serves, plus its branding.
 *
 * Nothing here is ever sent to the API: it exists purely so the UI can show the right name, logo,
 * currency and time zone.
 */
@Injectable({ providedIn: 'root' })
export class OrganisationStore {
  private readonly document = inject(DOCUMENT);
  private readonly organisation = signal<OrganisationContext | null>(null);

  readonly current = this.organisation.asReadonly();
  readonly name = computed(() => this.organisation()?.name ?? '');
  readonly currency = computed(() => this.organisation()?.defaultCurrency ?? 'USD');
  readonly timeZone = computed(() => this.organisation()?.defaultTimeZone ?? 'UTC');
  readonly logoUrl = computed(() => this.organisation()?.branding?.logoUrl ?? null);
  /** Set for a demonstration organisation, whose every screen must say so. */
  readonly demo = computed(() => this.organisation()?.demo ?? null);

  setOrganisation(organisation: OrganisationContext): void {
    this.organisation.set(organisation);
    this.applyBranding(organisation.branding);
  }

  clear(): void {
    this.organisation.set(null);
    this.applyBranding(undefined);
  }

  /**
   * Applies the organisation's branding as CSS custom properties.
   *
   * Guarded rather than applied blindly: a customer who picks a pale yellow as their brand colour
   * should not end up with unreadable buttons, so a colour that fails contrast against white is
   * ignored and the default is kept.
   */
  private applyBranding(branding: OrganisationBranding | undefined): void {
    const root = this.document.documentElement;

    if (!branding?.primaryColor) {
      root.style.removeProperty('--gggs-color-primary');
      return;
    }

    if (OrganisationStore.hasSufficientContrast(branding.primaryColor)) {
      root.style.setProperty('--gggs-color-primary', branding.primaryColor);
    } else {
      console.warn(
        `Brand colour ${branding.primaryColor} fails contrast against white text; keeping the default.`,
      );
    }
  }

  /** WCAG contrast of white text on the given background; 4.5:1 is the AA threshold for body text. */
  private static hasSufficientContrast(hexColor: string): boolean {
    const match = /^#?([0-9a-f]{6})$/i.exec(hexColor.trim());
    if (!match) {
      return false;
    }

    const value = Number.parseInt(match[1], 16);
    const channels = [(value >> 16) & 255, (value >> 8) & 255, value & 255].map(
      (channel) => {
        const normalized = channel / 255;
        return normalized <= 0.03928
          ? normalized / 12.92
          : ((normalized + 0.055) / 1.055) ** 2.4;
      },
    );

    const luminance =
      0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
    const contrastWithWhite = 1.05 / (luminance + 0.05);

    return contrastWithWhite >= 4.5;
  }
}

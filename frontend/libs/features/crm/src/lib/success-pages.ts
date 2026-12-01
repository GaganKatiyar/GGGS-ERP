import { ChangeDetectionStrategy, Component, ViewEncapsulation, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { HealthItem } from './crm-models';
import { CrmAvatar, CrmChip, errorText, money, shortDate } from './crm-shared';

/** CRM › Account health: every customer scored, worst first, with what is pulling it down. */
@Component({
  selector: 'gggs-crm-health-page',
  imports: [Skeleton, CrmChip, CrmAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Account health</h1><p>Out of 100: no contact for 30 or 60 days and a renewal within 90 days (or missed) take points off. Customer support issues are handled by the project team in Projects. Revenue is won deals in the last 12 months.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Customer</th><th>Health</th><th>Why</th><th class="crm-r">Revenue, 12 months</th><th>Renews</th><th>Owner</th></tr></thead>
            <tbody>
              @for (row of list; track row.companyId) {
                <tr class="crm-link" (click)="open(row.companyId)">
                  <td><b>{{ row.name }}</b></td>
                  <td><span class="crm-score" [class.crm-score--hot]="row.score < 55" [class.crm-score--warm]="row.score >= 55 && row.score < 70" [style.background]="row.score >= 70 ? 'var(--gggs-color-success-subtle)' : null" [style.color]="row.score >= 70 ? 'var(--gggs-color-success)' : null">{{ row.score }}</span></td>
                  <td>{{ row.signals.join(' · ') }}</td>
                  <td class="crm-r">{{ money(row.arr, row.currency) }}</td>
                  <td>{{ date(row.renewalOn) }} @if (soon(row.renewalOn)) {<gggs-crm-chip label="Within 90 days" tone="warn" />}</td>
                  <td><gggs-crm-avatar [name]="row.ownerName" /></td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No customers yet. Companies become customers when a deal is won or a booking approved.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
  `,
})
export class CrmHealthPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly rows = signal<readonly HealthItem[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.health().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'Account health could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected soon(iso: string | null): boolean {
    return !!iso && new Date(iso).getTime() - Date.now() < 90 * 86400000;
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/companies', id]);
  }
}

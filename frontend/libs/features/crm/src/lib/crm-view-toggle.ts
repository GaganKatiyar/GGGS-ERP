import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';

/** One side of a view toggle. */
export interface CrmView {
  readonly key: string;
  readonly label: string;
  readonly icon: string;
  readonly route: string;
}

/** Prospect database: the company list and Import prospects. */
export const PROSPECT_VIEWS: readonly CrmView[] = [
  { key: 'list', label: 'Companies', icon: 'pi pi-building', route: '/crm/companies' },
  { key: 'import', label: 'Import', icon: 'pi pi-upload', route: '/crm/companies/import' },
];

/**
 * Switches between two pages that share one CRM tab. Each page sits under the tab's route, so the tab
 * stays lit whichever side is open.
 */
@Component({
  selector: 'gggs-crm-view-toggle',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="btn-group" role="group" [attr.aria-label]="label()">
      @for (view of views(); track view.key) {
        <a class="btn" [class.btn--primary]="view.key === active()" [routerLink]="view.route" [attr.aria-current]="view.key === active() ? 'page' : null">
          <i [class]="view.icon" aria-hidden="true"></i> {{ view.label }}
        </a>
      }
    </div>
  `,
})
export class CrmViewToggle {
  readonly views = input.required<readonly CrmView[]>();
  readonly active = input.required<string>();
  readonly label = input('Choose a view');
}

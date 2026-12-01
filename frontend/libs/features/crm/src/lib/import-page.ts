import { ChangeDetectionStrategy, Component, ViewEncapsulation, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CrmApi } from './crm-api';
import type { ImportPreview, ImportResult } from './crm-models';
import { CrmViewToggle, PROSPECT_VIEWS } from './crm-view-toggle';
import { CrmChip, errorText } from './crm-shared';

/** Headers the import matches on its own (CompanyService.HeaderMap on the API). */
const SAMPLE_COLUMNS = ['Company name', 'Website', 'Industry', 'City', 'Country', 'Company size', 'Company phone', 'Company LinkedIn', 'First name', 'Last name', 'Job title', 'Email', 'Mobile'];

const SAMPLE_ROWS = [
  ['Acme Analytics Pvt Ltd', 'acmeanalytics.example', 'Software', 'Bengaluru', 'India', '250', '+91 80 4000 1000', 'https://www.linkedin.com/company/acme-analytics', 'Ravi', 'Kumar', 'Head of Engineering', 'ravi.kumar@acmeanalytics.example', '+91 98450 11111'],
  ['Acme Analytics Pvt Ltd', 'acmeanalytics.example', 'Software', 'Bengaluru', 'India', '250', '+91 80 4000 1000', 'https://www.linkedin.com/company/acme-analytics', 'Neha', 'Gupta', 'Procurement Manager', 'neha.gupta@acmeanalytics.example', '+91 98450 22222'],
  ['Northwind Retail', 'northwindretail.example', 'Retail', 'Mumbai', 'India', '1200', '+91 22 6100 2000', '', 'Arjun', 'Mehta', 'CTO', 'arjun.mehta@northwindretail.example', ''],
  ['Bluefin Logistics, Inc.', 'bluefinlogistics.example', 'Logistics', 'Singapore', 'Singapore', '80', '', '', 'Li', 'Wei', 'Operations Director', 'li.wei@bluefinlogistics.example', '+65 9123 4567'],
];

function csvCell(value: string): string {
  return /[",\r\n]/.test(value) ? `"${value.replace(/"/g, '""')}"` : value;
}

/**
 * CRM › Import prospects: a CSV from LinkedIn, Apollo or ZoomInfo in three steps. Columns are
 * matched for you; every row is checked first, and nothing is written until you import.
 */
@Component({
  selector: 'gggs-crm-import-page',
  imports: [FormsModule, RouterLink, CrmChip, CrmViewToggle],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Import prospects</h1><p>Companies and their contacts from a CSV. Companies already here are matched by website, then by name when there is no website; their new contacts are added to them.</p></div>
        <div class="crm-acts">
          <gggs-crm-view-toggle [views]="views" active="import" label="Prospect database view" />
          <button type="button" class="btn" (click)="downloadSample()"><i class="pi pi-download" aria-hidden="true"></i> Download sample file</button>
        </div>
      </div>
      <section class="crm-card">
        <div class="crm-steps" style="margin-bottom: 1rem">
          @for (label of ['Upload file', 'Match columns', 'Check and import']; track label; let i = $index) {
            <span [class.crm-on]="step() === i + 1" [class.crm-ok]="step() > i + 1"><b>{{ step() > i + 1 ? '✓' : i + 1 }}</b>{{ label }}</span>
          }
        </div>
        @if (error()) {
          <p class="alert alert--danger" role="alert">{{ error() }}</p>
        }
        @switch (step()) {
          @case (1) {
            <label class="crm-drop" for="crm-import-file">
              <b style="font-size: 1rem">Choose a CSV file</b>
              <span class="crm-sub">In Excel: File › Save as › CSV UTF-8. Up to 5,000 rows and 5 MB.</span>
              <input id="crm-import-file" type="file" accept=".csv,.txt" [disabled]="busy()" (change)="choose($any($event.target).files?.[0])" />
            </label>
            <p class="crm-sub" style="margin-top: 0.75rem">
              Not sure of the layout? Use <b>Download sample file</b> above, fill it in and upload it here. One row per contact; repeat the company on each of its contacts' rows.
            </p>
          }
          @case (2) {
            @if (preview(); as p) {
              <p><b>{{ file()?.name }}</b> · {{ p.rows }} rows · {{ p.columns.length }} columns. {{ matched() }} matched for you; check them.</p>
              <div class="table-wrap">
                <table class="table crm-table">
                  <thead><tr><th>Column in your file</th><th>Goes into</th><th>First row</th></tr></thead>
                  <tbody>
                    @for (column of p.columns; track column.header) {
                      <tr>
                        <td><b>{{ column.header }}</b></td>
                        <td>
                          <select [ngModel]="mapping()[column.header] ?? ''" (ngModelChange)="map(column.header, $event)" [attr.aria-label]="'Field for ' + column.header">
                            <option value="">Skip this column</option>
                            @for (field of p.fields; track field.key) {
                              <option [value]="field.key">{{ field.label }}</option>
                            }
                          </select>
                        </td>
                        <td class="crm-muted">{{ column.sample ?? '' }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <div class="crm-acts" style="margin-top: 0.75rem">
                <button type="button" class="btn" (click)="reset()">Choose another file</button>
                <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="run(false)">Check rows</button>
              </div>
            }
          }
          @case (3) {
            @if (result(); as r) {
              @if (r.applied) {
                <div class="crm-note crm-note--ok">Imported: {{ r.created }} new companies and {{ r.contactsAdded }} contacts added, {{ r.matched }} existing companies topped up.</div>
              }
              <div class="crm-counts" style="margin: 0.75rem 0">
                <div><span class="crm-sub">New companies</span><b>{{ r.created }}</b></div>
                <div><span class="crm-sub">Already in the CRM</span><b>{{ r.matched }}</b></div>
                <div><span class="crm-sub">Repeated in the file</span><b>{{ r.repeated }}</b></div>
                <div><span class="crm-sub">Contacts to add</span><b>{{ r.contactsAdded }}</b></div>
                <div><span class="crm-sub">Rows with errors</span><b [class.text-danger]="r.errors > 0">{{ r.errors }}</b></div>
              </div>
              @if (r.report.length) {
                <div class="table-wrap">
                  <table class="table crm-table">
                    <thead><tr><th>Line</th><th>Result</th><th>Detail</th></tr></thead>
                    <tbody>
                      @for (row of r.report; track $index) {
                        <tr><td>{{ row.line }}</td><td><gggs-crm-chip [label]="row.outcome" [tone]="tone(row.outcome)" /></td><td>{{ row.detail }}</td></tr>
                      }
                    </tbody>
                  </table>
                </div>
              }
              <div class="crm-acts" style="margin-top: 0.75rem">
                @if (r.applied) {
                  <a class="btn btn--primary" routerLink="/crm/companies">Open the prospect database</a>
                  <button type="button" class="btn" (click)="reset()">Import another file</button>
                } @else {
                  <button type="button" class="btn" (click)="step.set(2)">Back</button>
                  <button type="button" class="btn btn--primary" [disabled]="busy() || r.created + r.matched + r.repeated === 0" (click)="run(true)">Import {{ r.created }} companies</button>
                }
              </div>
            }
          }
        }
      </section>
    </div>
  `,
})
export class CrmImportPage {
  protected readonly views = PROSPECT_VIEWS;
  private readonly api = inject(CrmApi);
  protected readonly step = signal(1);
  protected readonly file = signal<File | null>(null);
  protected readonly preview = signal<ImportPreview | null>(null);
  protected readonly mapping = signal<Record<string, string | null>>({});
  protected readonly result = signal<ImportResult | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** A ready-to-fill CSV whose headers all match on their own; Acme has two contacts to show how rows group. */
  protected downloadSample(): void {
    const csv = [SAMPLE_COLUMNS, ...SAMPLE_ROWS].map((row) => row.map(csvCell).join(',')).join('\r\n');
    // The byte-order mark makes Excel open the file as UTF-8.
    const blob = new Blob(['﻿' + csv + '\r\n'], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'crm-prospects-sample.csv';
    link.click();
    URL.revokeObjectURL(url);
  }

  protected matched(): number {
    return Object.values(this.mapping()).filter(Boolean).length;
  }

  protected async choose(file: File | undefined): Promise<void> {
    if (!file) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const preview = await this.api.previewImport(file);
      this.file.set(file);
      this.preview.set(preview);
      this.mapping.set(Object.fromEntries(preview.columns.map((column) => [column.header, column.field])));
      this.step.set(2);
    } catch (error) {
      this.error.set(errorText(error, 'The file could not be read.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected map(header: string, field: string): void {
    this.mapping.update((mapping) => ({ ...mapping, [header]: field || null }));
  }

  protected async run(apply: boolean): Promise<void> {
    const file = this.file();
    if (!file) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      this.result.set(await this.api.runImport(file, this.mapping(), apply));
      this.step.set(3);
      if (apply) {
        this.api.forgetOptions();
      }
    } catch (error) {
      this.error.set(errorText(error, 'The rows could not be checked.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected reset(): void {
    this.step.set(1);
    this.file.set(null);
    this.preview.set(null);
    this.result.set(null);
    this.error.set(null);
  }

  protected tone(outcome: string): string {
    return outcome === 'Error' ? 'bad' : outcome === 'Matched' ? 'info' : outcome === 'Repeated' || outcome === 'Warning' ? 'warn' : '';
  }
}

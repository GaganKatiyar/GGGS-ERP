import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmActivity } from './crm-activity';
import { CrmApi } from './crm-api';
import { CrmCompanyDialog, CrmDealDialog, type DealDialogSeed } from './crm-dialogs';
import type { CompanyDetail, CompanyList, ContactInput, ContactItem, DealDetail, DuplicatePair, LifecycleStage } from './crm-models';
import { CrmAvatar, CrmChip, LEAD_LABEL, LEAD_TONE, LIFECYCLE, LIFECYCLE_TONE, TICKET_LABEL, errorText, money, shortDate } from './crm-shared';

/** CRM › Prospect database: every company, from a bought list to a paying customer. */
@Component({
  selector: 'gggs-crm-companies-page',
  imports: [RouterLink, Skeleton, CrmAvatar, CrmChip, CrmCompanyDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div>
          <h1>Prospect database</h1>
          <p>One record per company from first import to paying customer. ERP customers are here too, linked to Customers; nothing is kept twice.</p>
        </div>
        @if (canManage) {
          <div class="crm-acts">
            <a class="btn" routerLink="/crm/import"><i class="pi pi-upload" aria-hidden="true"></i> Import prospects</a>
            <button type="button" class="btn btn--primary" (click)="addOpen.set(true)"><i class="pi pi-plus" aria-hidden="true"></i> Add company</button>
          </div>
        }
      </div>
      <div class="crm-filters">
        <button type="button" class="crm-pill" [attr.aria-pressed]="lifecycle() === ''" (click)="pick('')">All <i>{{ list()?.total ?? '' }}</i></button>
        @for (stage of stages; track stage) {
          @if (countOf(stage)) {
            <button type="button" class="crm-pill" [attr.aria-pressed]="lifecycle() === stage" (click)="pick(stage)">{{ stage }} <i>{{ countOf(stage) }}</i></button>
          }
        }
        <span class="grow"></span>
        <input type="search" placeholder="Search name, website or city" [value]="q()" (input)="search($any($event.target).value)" aria-label="Search companies" />
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (list(); as l) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Company</th><th>Industry</th><th>City</th><th>Lifecycle</th><th class="crm-r">Contacts</th><th class="crm-r">Open pipeline</th><th>Territory</th><th>Owner</th></tr></thead>
            <tbody>
              @for (row of l.items; track row.id) {
                <tr class="crm-link" (click)="open(row.id)">
                  <td><b>{{ row.name }}</b><span class="crm-sub">{{ row.domain ?? 'No website' }}</span></td>
                  <td>{{ row.industry ?? '—' }}</td>
                  <td>{{ row.city ?? '—' }}</td>
                  <td><gggs-crm-chip [label]="row.lifecycle" [tone]="tones[row.lifecycle]" /></td>
                  <td class="crm-r">{{ row.contacts }}</td>
                  <td class="crm-r">{{ row.openDeals ? money(row.openAmount, l.currency) + ' · ' + row.openDeals : '—' }}</td>
                  <td>{{ row.territoryName ?? '—' }}</td>
                  <td><gggs-crm-avatar [name]="row.ownerName" /></td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="crm-empty">No companies match. Import a list or add one.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-crm-company-dialog [(visible)]="addOpen" (saved)="open($event.row.id)" />
  `,
})
export class CrmCompaniesPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly canManage = inject(PermissionStore).has('crm.prospect.manage');
  protected readonly stages = LIFECYCLE;
  protected readonly tones = LIFECYCLE_TONE;
  protected readonly list = signal<CompanyList | null>(null);
  protected readonly lifecycle = signal<LifecycleStage | ''>('');
  protected readonly q = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly addOpen = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.list.set(await this.api.companies({ q: this.q(), lifecycle: this.lifecycle() }));
      this.error.set(null);
    } catch (error) {
      this.error.set(errorText(error, 'The companies could not be loaded.'));
    }
  }

  protected countOf(stage: LifecycleStage): number {
    return this.list()?.counts.find((row) => row.key === stage)?.count ?? 0;
  }

  protected pick(stage: LifecycleStage | ''): void {
    this.lifecycle.set(stage);
    void this.load();
  }

  protected search(value: string): void {
    this.q.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => void this.load(), 250);
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/companies', id]);
  }
}

/** A company: its deals, contacts, leads, tickets, activity and, for a customer, its health. */
@Component({
  selector: 'gggs-crm-company-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, CrmChip, CrmAvatar, CrmActivity, CrmCompanyDialog, CrmDealDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (company(); as c) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/companies">← Prospect database</a>
            <h1>{{ c.row.name }}</h1>
            <p>{{ c.row.industry ?? 'Industry not set' }} · {{ c.row.city ?? 'City not set' }}{{ c.row.domain ? ' · ' + c.row.domain : '' }}</p>
          </div>
          <div class="crm-acts">
            @if (canManage) {
              <button type="button" class="btn" (click)="editOpen.set(true)"><i class="pi pi-pencil" aria-hidden="true"></i> Edit</button>
            }
            @if (canDeal) {
              <button type="button" class="btn btn--primary" (click)="newDeal(c)"><i class="pi pi-plus" aria-hidden="true"></i> New deal</button>
            }
          </div>
        </div>
        @if (c.row.clientId) {
          <div class="crm-note crm-note--ok">This company is an ERP customer. <a [routerLink]="['/clients', c.row.clientId]">Open it in Customers</a></div>
        }
        <div class="crm-kpis">
          <div class="crm-card crm-kpi"><span>Lifecycle</span><b><gggs-crm-chip [label]="c.row.lifecycle" [tone]="tones[c.row.lifecycle]" /></b></div>
          <div class="crm-card crm-kpi"><span>Open pipeline</span><b>{{ money(c.row.openAmount) }}</b><span>{{ c.row.openDeals }} deals</span></div>
          <div class="crm-card crm-kpi"><span>Won to date</span><b>{{ money(won()) }}</b></div>
          <div class="crm-card crm-kpi"><span>Health</span><b>{{ c.health ? c.health.score + ' / 100' : '—' }}</b><span>{{ c.health ? (c.renewalOn ? 'renews ' + date(c.renewalOn) : 'no renewal date') : 'not a customer yet' }}</span></div>
        </div>
        <div class="crm-g2">
          <div class="crm-stack">
            <section class="crm-card">
              <h3>Deals</h3>
              <div class="table-wrap">
                <table class="table crm-table">
                  <thead><tr><th>Deal</th><th>Stage</th><th>Close</th><th>Owner</th><th class="crm-r">Amount</th></tr></thead>
                  <tbody>
                    @for (deal of c.deals; track deal.id) {
                      <tr class="crm-link" (click)="openDeal(deal.id)">
                        <td><b>{{ deal.name }}</b></td>
                        <td><gggs-crm-chip [label]="deal.stageName" [tone]="deal.stageKind === 'Won' ? 'ok' : deal.stageKind === 'Lost' ? 'bad' : ''" /></td>
                        <td>{{ date(deal.closeOn) }}</td>
                        <td><gggs-crm-avatar [name]="deal.ownerName" /></td>
                        <td class="crm-r">{{ money(deal.amount, deal.currency) }}</td>
                      </tr>
                    } @empty {
                      <tr><td colspan="5" class="crm-empty">No deals yet.</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>
            <section class="crm-card">
              <h3>Activity</h3>
              <gggs-crm-activity [items]="c.activities" [companyId]="c.row.id" [canLog]="canDeal" [showDeal]="true" (changed)="reload()" />
            </section>
          </div>
          <div class="crm-stack">
            <section class="crm-card">
              <h3>Contacts
                @if (canManage) {
                  <button type="button" class="btn btn--sm" (click)="editContact(null)">Add contact</button>
                }
              </h3>
              @for (contact of c.contacts; track contact.id) {
                <button type="button" class="crm-mini" style="width: 100%; text-align: left; background: none; cursor: pointer" (click)="editContact(contact)">
                  <b>{{ contact.name }}</b><span class="crm-sub">{{ contact.title ?? '' }}{{ contact.email ? ' · ' + contact.email : '' }}{{ contact.phone ? ' · ' + contact.phone : '' }}</span>
                </button>
              } @empty {
                <p class="crm-hint">No contacts yet.</p>
              }
            </section>
            @if (c.health; as h) {
              <section class="crm-card">
                <h3>Health <span class="crm-score" [class.crm-score--hot]="h.score < 55" [class.crm-score--warm]="h.score >= 55 && h.score < 70">{{ h.score }}</span></h3>
                <ul style="margin: 0; padding-left: 1.1rem">
                  @for (signal of h.signals; track signal) {
                    <li>{{ signal }}</li>
                  }
                </ul>
              </section>
            }
            <section class="crm-card">
              <h3>Leads</h3>
              @for (lead of c.leads; track lead.id) {
                <a class="crm-mini" [routerLink]="['/crm/leads', lead.id]"><b>{{ lead.name }} <gggs-crm-chip [label]="leadLabel[lead.status]" [tone]="leadTone[lead.status]" /></b><span class="crm-sub">{{ lead.title ?? '' }}</span></a>
              } @empty {
                <p class="crm-hint">No leads.</p>
              }
            </section>
            <section class="crm-card">
              <h3>Customer tickets</h3>
              @for (ticket of c.tickets; track ticket.id) {
                <div class="crm-mini"><b>{{ ticket.code }} · {{ ticket.subject }} <gggs-crm-chip [label]="ticketLabel[ticket.status]" /></b></div>
              } @empty {
                <p class="crm-hint">No tickets.</p>
              }
            </section>
            <section class="crm-card">
              <h3>Company</h3>
              <dl class="crm-dl">
                <dt>Country</dt><dd>{{ c.country ?? '—' }}</dd>
                <dt>Employees</dt><dd>{{ c.employeeCount ?? '—' }}</dd>
                <dt>Phone</dt><dd>{{ c.phone ?? '—' }}</dd>
                <dt>Territory</dt><dd>{{ c.row.territoryName ?? '—' }}</dd>
                <dt>Owner</dt><dd>{{ c.row.ownerName ?? 'Nobody yet' }}</dd>
                <dt>Source</dt><dd>{{ c.source ?? '—' }}</dd>
                @if (c.notes) {
                  <dt>Notes</dt><dd style="white-space: pre-line">{{ c.notes }}</dd>
                }
              </dl>
            </section>
          </div>
        </div>
        <gggs-crm-company-dialog [(visible)]="editOpen" [company]="c" (saved)="company.set($event)" />
      } @else if (!error()) {
        <gggs-skeleton [lines]="10" />
      }
    </div>
    <gggs-crm-deal-dialog [(visible)]="dealOpen" [seed]="seed()" (saved)="createdDeal($event)" />
    <gggs-form-dialog [(visible)]="contactOpen" [title]="contactId() ? 'Edit contact' : 'Add a contact'" [busy]="busy()" [error]="contactError()" (save)="saveContact()">
      <div class="form-grid">
        <label class="field"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [(ngModel)]="contact.name" name="name" /></label>
        <label class="field"><span class="field__label">Job title</span><input type="text" maxlength="150" [(ngModel)]="contact.title" name="title" /></label>
        <label class="field"><span class="field__label">Email</span><input type="email" maxlength="256" [(ngModel)]="contact.email" name="email" /></label>
        <label class="field"><span class="field__label">Phone</span><input type="text" maxlength="50" [(ngModel)]="contact.phone" name="phone" /></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmCompanyPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  private readonly permissions = inject(PermissionStore);

  readonly id = input.required<string>();

  protected readonly canManage = this.permissions.has('crm.prospect.manage');
  protected readonly canDeal = this.permissions.has('crm.deal.manage');
  protected readonly tones = LIFECYCLE_TONE;
  protected readonly leadLabel = LEAD_LABEL;
  protected readonly leadTone = LEAD_TONE;
  protected readonly ticketLabel = TICKET_LABEL;
  protected readonly company = signal<CompanyDetail | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly editOpen = signal(false);
  protected readonly dealOpen = signal(false);
  protected readonly seed = signal<DealDialogSeed | null>(null);
  protected readonly contactOpen = signal(false);
  protected readonly contactId = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly contactError = signal<string | null>(null);
  protected contact: { name: string; title: string; email: string; phone: string } = { name: '', title: '', email: '', phone: '' };
  protected readonly won = computed(() => (this.company()?.deals ?? []).filter((deal) => deal.stageKind === 'Won').reduce((sum, deal) => sum + deal.amount, 0));

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  private async load(id: string): Promise<void> {
    try {
      this.company.set(await this.api.company(id));
      this.error.set(null);
    } catch (error) {
      this.error.set(errorText(error, 'The company could not be loaded.'));
    }
  }

  protected reload(): void {
    void this.load(this.id());
  }

  protected money(value: number, currency = 'INR'): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected openDeal(id: string): void {
    void this.router.navigate(['/crm/pipeline', id]);
  }

  protected newDeal(company: CompanyDetail): void {
    this.seed.set({ title: `New deal with ${company.row.name}`, values: { companyId: company.row.id, name: `${company.row.name}: ` } });
    this.dealOpen.set(true);
  }

  protected createdDeal(deal: DealDetail): void {
    void this.router.navigate(['/crm/pipeline', deal.row.id]);
  }

  protected editContact(contact: ContactItem | null): void {
    if (!this.canManage) {
      return;
    }

    this.contactId.set(contact?.id ?? null);
    this.contact = { name: contact?.name ?? '', title: contact?.title ?? '', email: contact?.email ?? '', phone: contact?.phone ?? '' };
    this.contactError.set(null);
    this.contactOpen.set(true);
  }

  protected async saveContact(): Promise<void> {
    const body: ContactInput = { name: this.contact.name.trim(), title: this.contact.title || null, email: this.contact.email || null, phone: this.contact.phone || null, linkedIn: null };
    if (!body.name) {
      this.contactError.set('Give the contact a name.');
      return;
    }

    this.busy.set(true);
    try {
      await this.api.saveContact(this.id(), this.contactId(), body);
      this.contactOpen.set(false);
      this.reload();
    } catch (error) {
      this.contactError.set(errorText(error, 'The contact could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** CRM › Duplicates: companies that look like the same one, to merge. */
@Component({
  selector: 'gggs-crm-duplicates-page',
  imports: [RouterLink, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Duplicates</h1><p>Companies with the same website, or the same name when neither has one. Keep one: the other's contacts, leads, deals, activity and tickets move to it.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (pairs(); as list) {
        @for (pair of list; track pair.first.id + pair.second.id) {
          <section class="crm-card">
            <h3>{{ pair.reason }}</h3>
            <div class="crm-pair">
              @for (side of [pair.first, pair.second]; track side.id; let i = $index) {
                <div>
                  <a [routerLink]="['/crm/companies', side.id]"><b>{{ side.name }}</b></a>
                  <span class="crm-sub">{{ side.city ?? 'No city' }} · {{ side.contacts }} contacts · {{ side.openDeals }} open deals · {{ side.ownerName ?? 'no owner' }}{{ side.clientId ? ' · ERP customer' : '' }}</span>
                  <div style="margin-top: 0.6rem">
                    <button type="button" class="btn btn--sm" [class.btn--primary]="i === 0" [disabled]="busy()" (click)="merge(side.id, i === 0 ? pair.second.id : pair.first.id)">Keep this one</button>
                  </div>
                </div>
              }
            </div>
          </section>
        } @empty {
          <div class="crm-card crm-empty">No duplicates found.</div>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
    </div>
  `,
})
export class CrmDuplicatesPage {
  private readonly api = inject(CrmApi);
  protected readonly pairs = signal<readonly DuplicatePair[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.pairs.set(await this.api.duplicates());
    } catch (error) {
      this.error.set(errorText(error, 'The duplicates could not be loaded.'));
    }
  }

  protected async merge(keepId: string, otherId: string): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.merge(keepId, otherId);
      await this.load();
    } catch (error) {
      this.error.set(errorText(error, 'The companies could not be merged.'));
    } finally {
      this.busy.set(false);
    }
  }
}

import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { BillingDraft, BillingFile, DraftPerson, PersonAdjustment } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { MODEL_LABEL, REQUEST_LABEL, STATE_LABEL, STATE_TONE, day, hours, isTimeBased, message, money, period } from './billing-shared';

/**
 * Raising a billing milestone or period for billing (and resending it after it was returned). Fixed price bills the
 * milestone's amount once it is delivered and accepted; time and material bills the hours the project manager enters for
 * each person on the team, by role, at their rates: the hours worked (as the customer's timesheet shows them), the hours
 * to bill out of them and banked hours to add, or units for someone billed per server or environment. Hours worked but not billed are
 * banked. A customer-approved timesheet goes with it, or the reason there is none.
 */
@Component({
  selector: 'gggs-raise-billing-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .r-top { display: flex; flex-wrap: wrap; gap: 1rem; align-items: center; justify-content: space-between; }
    .r-amount { text-align: end; }
    .r-amount b { display: block; font-size: 1.75rem; font-weight: 700; letter-spacing: -0.02em; color: var(--gggs-color-primary); font-variant-numeric: tabular-nums; }
    .r-layout { display: flex; flex-wrap: wrap; gap: 0.75rem; align-items: flex-start; }
    .r-aside { flex: 1 1 15rem; max-width: 100%; }
    .r-main { flex: 999 1 34rem; min-width: 0; display: grid; gap: 0.75rem; }
    .r-ref { display: flex; justify-content: space-between; align-items: center; gap: 0.5rem; padding: 0.45rem 0.6rem; border: 1px solid var(--gggs-color-border); border-radius: 0.6rem; background: var(--gggs-color-surface); box-shadow: inset 0 1px 0 var(--s-hi), 0 2px 6px -4px rgb(16 24 40 / 35%); text-decoration: none; color: inherit; font-size: 0.8125rem; }
    .r-ref:hover { border-color: var(--gggs-color-primary); }
    .r-lock { display: flex; gap: 0.5rem; align-items: center; font-size: 0.78rem; color: var(--gggs-color-text-subtle); background: var(--gggs-color-surface-sunken); border-radius: 0.6rem; padding: 0.5rem 0.6rem; box-shadow: var(--s-press); }
    .r-band { display: grid; gap: 0.4rem; padding: 0.6rem; border-radius: 0.85rem; background: var(--gggs-color-surface-sunken); box-shadow: var(--s-press); }
    .r-band__h { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 0.5rem; align-items: baseline; padding: 0 0.4rem; }
    .r-cols, .r-person { display: grid; grid-template-columns: 1.75rem minmax(9rem, 1.7fr) repeat(7, minmax(4.8rem, 1fr)); gap: 0.5rem; align-items: center; }
    .r-person input[type='number'] { width: 100%; max-width: 5.6rem; text-align: end; font-size: 0.8125rem; padding: 0.25rem 0.4rem; justify-self: end; }
    .r-files { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; }
    .r-file { display: inline-flex; align-items: center; gap: 0.4rem; padding: 0.3rem 0.6rem; border: 1px solid var(--gggs-color-border); border-radius: 0.55rem; background: var(--gggs-color-surface); font-size: 0.8125rem; box-shadow: inset 0 1px 0 var(--s-hi), 0 2px 6px -4px rgb(16 24 40 / 35%); }
    .r-drop { border: 1px dashed var(--gggs-color-border-strong); border-radius: 0.75rem; padding: 0.75rem; background: var(--gggs-color-surface-sunken); box-shadow: var(--s-press); display: grid; gap: 0.5rem; }
    .r-plus { color: var(--s-ok); }
    .r-minus { color: var(--s-crit); }
    .r-cols { padding: 0 0.95rem; font-size: 0.68rem; font-weight: 600; letter-spacing: 0.04em; text-transform: uppercase; color: var(--gggs-color-text-muted); }
    .r-person { padding: 0.45rem 0.6rem; border-radius: 0.7rem; background: linear-gradient(180deg, var(--gggs-color-surface-raised), var(--gggs-color-surface)); box-shadow: var(--s-raise); }
    .r-person--out { opacity: 0.55; }
    .r-cols span:not(:nth-child(2)), .r-person > span:not(:nth-child(2)) { text-align: end; }
    .r-scroll { overflow-x: auto; }
    .r-scroll > div { min-width: 62rem; display: grid; gap: 0.6rem; }
    .r-total { display: flex; justify-content: space-between; padding: 0.25rem 0.95rem; font-weight: 700; }
    .r-total b { color: var(--gggs-color-primary); font-size: 1.05rem; }
    .r-actions { display: flex; flex-wrap: wrap; gap: 0.5rem; justify-content: flex-end; align-items: flex-end; }
    .r-actions .s-f { flex: 1 1 18rem; }
    .r-chip { font-size: 0.72rem; padding: 0.05rem 0.45rem; border-radius: 999px; background: var(--gggs-color-warning-subtle); border: 1px solid var(--gggs-color-border); }
    .r-chip--crit { background: var(--gggs-color-danger-subtle); }
  `,
  template: `
    <nav class="small"><a routerLink="/projects/milestones" [queryParams]="{ billing: 'raise' }">Project Milestones</a> · @if (draft(); as d) {<a [routerLink]="['/projects', d.projectId]" [queryParams]="{ tab: 'plan' }">{{ d.projectCode }} {{ d.projectName }}</a>}</nav>

    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }

    @if (draft(); as d) {
      <section class="s-sec r-top">
        <div class="stack-sm">
          <div class="s-pills">
            <span class="b-model" [class.b-model--fp]="!timeBased()" [class.b-model--tm]="timeBased()">{{ model(d.billingType) }}</span>
            <span [class]="'b-st b-st--' + tone[d.state]">{{ stateLabel[d.state] }}</span>
            @if (d.daysLate > 0 && (d.state === 'Ready' || d.state === 'Returned' || d.state === 'NotDue')) {
              <span class="b-late">{{ d.daysLate }} {{ d.daysLate === 1 ? 'day' : 'days' }} late</span>
            }
          </div>
          <h1>{{ d.state === 'Returned' ? 'Resend for billing' : 'Raise for billing' }}: {{ d.milestoneName }}</h1>
          <p class="muted small">{{ d.projectCode }} {{ d.projectName }} · {{ d.customerName ?? 'No customer' }}</p>
        </div>
        <div class="r-amount">
          <span class="muted small">Amount to bill</span>
          <b>{{ money(total(), d.currency) }}</b>
          <span class="muted xs">{{ timeBased() ? hours(totalHours()) + ' approved × rates' : (d.sharePercent ? d.sharePercent + '% of ' + money(d.contractValue, d.currency) : 'Milestone amount') }}</span>
        </div>
      </section>

      @if (done(); as text) {
        <p class="s-note s-note--ok" role="status">{{ text }}</p>
      }

      <div class="r-layout">
        <aside class="s-sec r-aside">
          <h2>Billing request</h2>
          <div class="stack-sm">
            @if (timeBased()) {
              <div class="s-kv"><span>Service period</span><b>{{ period(d.periodFrom, d.periodTo) }}</b></div>
            } @else {
              <div class="s-kv"><span>Bills for</span><b>Milestone</b></div>
            }
            <div class="s-kv"><span>Billing date</span><b>{{ day(d.dueDate) }}</b></div>
            <div class="s-kv"><span>Trigger status</span><b [class.b-late]="d.daysLate > 0 && canRaise()">{{ d.daysLate > 0 && canRaise() ? d.daysLate + ' days late' : stateLabel[d.state] }}</b></div>
            <div class="s-kv"><span>Billing unit</span><b>{{ timeBased() ? 'Hours' : 'Milestone' }}</b></div>
            @if (d.poNumber) {
              <div class="s-kv"><span>PO</span><b>{{ d.poNumber }}</b></div>
            }
            @if (d.contractValue) {
              <div class="s-kv"><span>Contract value</span><b>{{ money(d.contractValue, d.currency) }}</b></div>
            }
            <div class="s-kv"><span>Invoiced so far</span><b>{{ money(d.invoicedSoFar, d.currency) }}</b></div>
          </div>
          <div class="r-lock"><i class="pi pi-lock" aria-hidden="true"></i><span>{{ timeBased() ? 'Hours are entered by the project manager; rates come from the project rate card and team.' : 'The amount is locked from the booking.' }}</span></div>
          <h3>References</h3>
          <div class="stack-sm">
            @for (ref of d.references; track ref.kind) {
              @if (ref.link) {
                <a class="r-ref" [routerLink]="link(ref.link)" [queryParams]="query(ref.link)"><span><span class="s-tag">{{ ref.kind }}</span> {{ ref.label }}</span><i class="pi pi-arrow-up-right" aria-hidden="true"></i></a>
              } @else {
                <span class="r-ref"><span><span class="s-tag">{{ ref.kind }}</span> {{ ref.label }}</span></span>
              }
            }
          </div>
        </aside>

        <div class="r-main">
          @if (d.request?.status === 'Returned' && d.request?.decisionComment) {
            <p class="s-note s-note--warn"><b>Returned by {{ d.request?.decidedByName ?? 'the billing approver' }}:</b> {{ d.request?.decisionComment }}</p>
          }
          @if (d.request?.status === 'Rejected') {
            <p class="s-note s-note--crit"><b>Rejected:</b> {{ d.request?.decisionComment }}</p>
          }
          @for (warning of d.warnings; track warning) {
            <p class="s-note s-note--warn">{{ warning }}</p>
          }

          @if (locked(); as request) {
            <section class="s-sec">
              <div class="s-sec__h">
                <h2>What was raised</h2>
                <span class="small muted">{{ requestLabel[request.status] }} · raised {{ day(request.raisedOn) }} by {{ request.raisedByName ?? 'the project manager' }}</span>
              </div>
              <div class="s-gt">
                <table class="s-table">
                  <thead><tr><th scope="col">Line</th><th scope="col" class="r" style="width: 7rem">Hours worked</th><th scope="col" class="r" style="width: 6rem">Billed</th><th scope="col" class="r" style="width: 6rem">Banked added</th><th scope="col" class="r" style="width: 7rem">Qty</th><th scope="col" class="r" style="width: 7rem">Rate</th><th scope="col" class="r" style="width: 8rem">Amount</th></tr></thead>
                  <tbody>
                    @for (line of request.lines; track $index) {
                      <tr>
                        <td><span class="s-two">{{ line.description }}</span>@if (line.role) {<span class="s-two">{{ line.role }}</span>}</td>
                        <td class="r num">{{ line.customerHours !== undefined && line.customerHours !== null ? hours(line.customerHours) : '—' }}</td>
                        <td class="r num">{{ line.billedHours !== undefined && line.billedHours !== null ? hours(line.billedHours) : '—' }}</td>
                        <td class="r num">{{ line.addedHours ? hours(line.addedHours) : '—' }}</td>
                        <td class="r num">{{ line.unit ? line.quantity + ' ' + line.unit.toLowerCase() : line.kind === 'Hours' ? hours(line.quantity) : line.quantity }}</td>
                        <td class="r num">{{ money(line.rate, request.currency, 2) }}</td>
                        <td class="r num">{{ money(line.amount, request.currency, 2) }}</td>
                      </tr>
                    }
                  </tbody>
                  <tfoot><tr><td colspan="6">Total</td><td class="r">{{ money(request.amount, request.currency, 2) }}</td></tr></tfoot>
                </table>
              </div>
              @if (request.decidedOn && request.status !== 'Returned') {
                <p class="small muted">Decided {{ day(request.decidedOn) }} by {{ request.decidedByName ?? 'the billing approver' }}{{ request.decisionComment ? ': ' + request.decisionComment : '' }}</p>
              }
              @if (request.invoiceNumber) {
                <p class="small">Invoice {{ request.invoiceNumber }}{{ request.invoiceDueDate ? ', due ' + day(request.invoiceDueDate) : '' }}</p>
              }
            </section>
          } @else if (timeBased()) {
            <section class="s-sec">
              <div class="s-sec__h">
                <h2>Billing trigger · hours by role</h2>
                <p>Everyone billable on the project in {{ period(d.periodFrom, d.periodTo) }}. Enter the hours each person worked, as the customer's timesheet shows them, then bill all or part. Hours not billed are banked, and banked hours can be added to cover a short month.</p>
              </div>
              @if (!d.roles.length) {
                <p class="s-empty">Nobody billable is on the team in this period.</p>
              } @else {
                <div class="r-scroll">
                  <div>
                    <div class="r-cols"><span></span><span>Person</span><span>Hours worked</span><span>Hours to bill</span><span>Add banked</span><span>Total</span><span>Rate</span><span>Amount</span><span>Banked now</span></div>
                    @for (role of d.roles; track role.role) {
                      <div class="r-band">
                        <div class="r-band__h">
                          <span><b>{{ role.role }}</b> <span class="muted small">· {{ role.rate !== undefined && role.rate !== null ? money(role.rate, d.currency, 2) + (role.people[0]?.unit ? ' ' + (role.people[0].unit ?? '').toLowerCase() : '/h') : 'rates vary' }}</span></span>
                          <b class="num">{{ money(bandAmount(role.people), d.currency) }}</b>
                        </div>
                        @for (person of role.people; track person.employeeId) {
                          <div class="r-person" [class.r-person--out]="isOut(person)">
                            <input type="checkbox" [checked]="!isOut(person)" [disabled]="!canRaise()" (change)="toggle(person)" [attr.aria-label]="'Bill ' + person.name" />
                            <span>
                              <span class="s-two s-strong">{{ person.name }}</span>
                              <span class="s-two">
                                {{ (person.allocationPercent ?? 0) + '%' }} allocated
                              </span>
                            </span>
                            @if (person.unit) {
                              <span class="muted">—</span>
                              <span class="muted">—</span>
                              <span class="muted">—</span>
                              <input type="number" min="0" step="1" [value]="value(person, 'units')" [disabled]="!canRaise() || isOut(person)" (input)="set(person, 'units', $event)" [attr.aria-label]="'Units for ' + person.name" />
                            } @else {
                              <span>
                                <input type="number" min="0" step="0.5" [value]="value(person, 'customer')" [disabled]="!canRaise() || isOut(person)" (input)="set(person, 'customer', $event)" [attr.aria-label]="'Hours worked by ' + person.name" />
                              </span>
                              <input type="number" min="0" step="0.5" [value]="value(person, 'bill')" [disabled]="!canRaise() || isOut(person)" (input)="set(person, 'bill', $event)" [attr.aria-label]="'Hours to bill for ' + person.name" />
                              <span>
                                <input type="number" min="0" step="0.5" [value]="value(person, 'add')" [disabled]="!canRaise() || isOut(person) || person.banked <= 0" (input)="set(person, 'add', $event)" [attr.aria-label]="'Banked hours to add for ' + person.name" />
                                <span class="s-two xs muted">{{ person.banked > 0 ? hours(person.banked) + ' banked' : 'none banked' }}</span>
                              </span>
                              <span class="num s-strong">{{ isOut(person) ? '—' : hours(quantity(person)) }}</span>
                            }
                            <span class="num">{{ person.rate !== undefined && person.rate !== null ? money(person.rate, d.currency, 2) : 'No rate' }}</span>
                            <span class="num s-strong">{{ isOut(person) ? '—' : money(amountOf(person), d.currency) }}</span>
                            <span class="num" [class.r-plus]="bankDelta(person) > 0" [class.r-minus]="bankDelta(person) < 0">{{ person.unit || isOut(person) ? '—' : (bankDelta(person) > 0 ? '+' : '') + hours(bankDelta(person)) }}</span>
                          </div>
                        }
                      </div>
                    }
                    <div class="r-total"><span>Total</span><span>{{ hours(totalHours()) }} · <b>{{ money(total(), d.currency) }}</b></span></div>
                  </div>
                </div>
              }
              @for (problem of problems(); track problem) {
                <p class="s-note s-note--warn">{{ problem }}</p>
              }
            </section>

            <section class="s-sec">
              <div class="s-sec__h">
                <h2>Support documents</h2>
                <p>The customer-approved timesheet, or a screenshot from the customer's time system.</p>
              </div>
              <div class="r-drop">
                <div class="r-files">
                  @for (file of files(); track file.id) {
                    <span class="r-file">
                      <i class="pi pi-file" aria-hidden="true"></i>
                      <a [href]="fileUrl(file)" target="_blank" rel="noopener">{{ file.fileName }}</a>
                      @if (canRaise()) {
                        <button type="button" class="btn btn--ghost btn--sm" [attr.aria-label]="'Remove ' + file.fileName" (click)="removeFile(file)"><i class="pi pi-times" aria-hidden="true"></i></button>
                      }
                    </span>
                  } @empty {
                    <span class="muted small">No file attached yet.</span>
                  }
                </div>
                @if (canRaise()) {
                  <label class="btn btn--sm" style="justify-self: start; cursor: pointer">
                    <i class="pi pi-paperclip" aria-hidden="true"></i> {{ uploading() ? 'Uploading…' : 'Attach file' }}
                    <input type="file" hidden accept=".pdf,.png,.jpg,.jpeg,.xlsx,.xls,.docx,.doc,.msg,.eml,.csv" (change)="upload($event)" />
                  </label>
                }
              </div>
              @if (canRaise() && !files().length) {
                <label class="s-f">
                  <span>Reason for no support document</span>
                  <input type="text" maxlength="500" placeholder="Only when nothing can be attached" [value]="reason()" (input)="reason.set($any($event.target).value)" />
                </label>
              }
            </section>
          } @else {
            <section class="s-sec">
              <h2>Milestone</h2>
              <div class="s-facts">
                <div><span>Share of contract</span><b>{{ d.sharePercent ? d.sharePercent + '%' : '—' }}</b></div>
                <div><span>Amount</span><b>{{ money(d.milestoneAmount, d.currency) }}</b></div>
                <div><span>Billing date</span><b>{{ day(d.dueDate) }}</b></div>
                <div><span>Delivered</span><b>{{ d.deliveredOn ? day(d.deliveredOn) : 'Not yet' }}</b></div>
              </div>
              <p class="s-note s-note--ok">Fixed price bills the milestone amount from the booking. No hours are needed.</p>
            </section>
            <section class="s-sec">
              <h2>Customer acceptance</h2>
              @if (!d.requiresAcceptance) {
                <p class="small muted">This milestone does not need the customer's acceptance.</p>
              } @else if (d.acceptedOn) {
                <div class="s-facts">
                  <div><span>Accepted by</span><b>{{ d.acceptedBy }}</b></div>
                  <div><span>Accepted on</span><b>{{ day(d.acceptedOn) }}</b></div>
                  <div class="s-full"><span>Evidence</span><b>{{ d.acceptanceEvidence || '—' }}</b></div>
                </div>
              } @else {
                <p class="s-note s-note--warn">Not accepted yet. Record it with <b>Customer accepted</b> in <a [routerLink]="['/projects', d.projectId]" [queryParams]="{ tab: 'plan' }">Phases &amp; milestones</a>.</p>
              }
            </section>
          }

          @if (canRaise()) {
            <section class="s-sec r-actions">
              <label class="s-f">
                <span>Note to accounts (optional)</span>
                <textarea maxlength="1000" placeholder="Anything the invoice should say, such as the customer's cost centre" [value]="note()" (input)="note.set($any($event.target).value)"></textarea>
              </label>
              <a class="btn" [routerLink]="['/projects', d.projectId]" [queryParams]="{ tab: 'plan' }">Back to plan</a>
              @if (needsDocument()) {
                <span class="small" style="color: var(--gggs-color-danger)">Attach the customer-approved timesheet, or give the reason there is none.</span>
              }
              <button type="button" class="btn btn--primary" [disabled]="busy() || total() <= 0 || needsDocument() || problems().length > 0" (click)="raise()">
                {{ d.state === 'Returned' ? 'Resend for billing' : 'Raise for billing' }} <i class="pi pi-arrow-right" aria-hidden="true"></i>
              </button>
            </section>
          } @else if (d.state === 'NotDue') {
            <p class="s-note">{{ timeBased() ? 'This period runs to ' + day(d.periodTo) + '. Raise it from then.' : 'Raise this once the milestone is delivered' + (d.requiresAcceptance ? ' and accepted by the customer.' : '.') }}</p>
          }
        </div>
      </div>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class RaiseBillingPage {
  private readonly api = inject(BillingApi);

  /** The project and billing milestone, from the route. */
  readonly id = input<string>();
  readonly milestoneId = input<string>();

  protected readonly stateLabel = STATE_LABEL;
  protected readonly requestLabel = REQUEST_LABEL;
  protected readonly tone = STATE_TONE;
  protected readonly day = day;
  protected readonly period = period;
  protected readonly money = money;
  protected readonly hours = hours;

  protected readonly draft = signal<BillingDraft | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly note = signal('');
  protected readonly reason = signal('');
  protected readonly files = signal<readonly BillingFile[]>([]);
  protected readonly uploading = signal(false);
  private readonly leftOut = signal<ReadonlySet<string>>(new Set());
  /** What the project manager typed per person: customer hours, hours to bill, banked hours to add, units. */
  private readonly edits = signal<ReadonlyMap<string, { customer?: number; bill?: number; add?: number; units?: number }>>(new Map());

  protected readonly timeBased = computed(() => isTimeBased(this.draft()?.billingType ?? ''));
  protected readonly canRaise = computed(() => this.draft()?.canRaise ?? false);
  /** Once raised (and not sent back), the request's own lines are what counts. */
  protected readonly locked = computed(() => {
    const request = this.draft()?.request;
    return request && request.status !== 'Returned' && request.status !== 'Rejected' ? request : null;
  });
  protected readonly totalHours = computed(() => this.people().filter((person) => !this.isOut(person) && !person.unit).reduce((sum, person) => sum + this.quantity(person), 0));
  protected readonly needsDocument = computed(() => !!this.draft()?.needsSupport && !this.files().length && !this.reason().trim());
  protected readonly problems = computed(() => {
    const list: string[] = [];
    for (const person of this.people()) {
      if (this.isOut(person) || person.unit) {
        continue;
      }
      if (this.value(person, 'bill') > this.value(person, 'customer')) {
        list.push(`${person.name}: hours to bill are more than the hours worked.`);
      }
      if (this.value(person, 'add') > person.banked) {
        list.push(`${person.name} has only ${person.banked} h banked.`);
      }
      if (this.quantity(person) > 0 && (person.rate === undefined || person.rate === null)) {
        list.push(`${person.name} has no billing rate. Set it on the project's Team.`);
      }
    }
    return list;
  });
  protected readonly total = computed(() => {
    const draft = this.draft();
    if (!draft) {
      return 0;
    }
    if (this.locked()) {
      return this.locked()?.amount ?? 0;
    }
    return this.timeBased() ? this.people().filter((person) => !this.isOut(person)).reduce((sum, person) => sum + this.amountOf(person), 0) : (draft.milestoneAmount ?? 0);
  });
  private readonly people = computed(() => this.draft()?.roles.flatMap((role) => role.people) ?? []);

  constructor() {
    effect(() => {
      const project = this.id();
      const milestone = this.milestoneId();
      if (project && milestone) {
        untracked(() => void this.load(project, milestone));
      }
    });
  }

  protected model(billingType: string): string {
    return MODEL_LABEL[billingType] ?? billingType;
  }

  protected isOut(person: DraftPerson): boolean {
    return this.leftOut().has(person.employeeId);
  }

  /** A person's figure as typed, else the default: nothing worked until entered, all of it to bill. */
  protected value(person: DraftPerson, field: 'customer' | 'bill' | 'add' | 'units'): number {
    const typed = this.edits().get(person.employeeId) ?? {};
    const customer = typed.customer ?? person.customerHours ?? 0;
    switch (field) {
      case 'customer':
        return customer;
      case 'bill':
        return typed.bill ?? person.billHours ?? customer;
      case 'add':
        return typed.add ?? person.addHours ?? 0;
      default:
        return typed.units ?? person.units ?? 0;
    }
  }

  protected set(person: DraftPerson, field: 'customer' | 'bill' | 'add' | 'units', event: Event): void {
    const raw = (event.target as HTMLInputElement).value;
    const next = new Map(this.edits());
    const current = { ...(next.get(person.employeeId) ?? {}) };
    const number = raw === '' ? 0 : Math.max(0, Number(raw));
    if (field === 'customer' && current.bill === undefined && person.billHours === undefined) {
      current.bill = number;
    }
    current[field] = number;
    next.set(person.employeeId, current);
    this.edits.set(next);
  }

  protected quantity(person: DraftPerson): number {
    return person.unit ? this.value(person, 'units') : this.value(person, 'bill') + this.value(person, 'add');
  }

  protected amountOf(person: DraftPerson): number {
    return Math.round(this.quantity(person) * (person.rate ?? 0) * 100) / 100;
  }

  /** Into the bank (worked, not billed) or out of it (banked hours added). */
  protected bankDelta(person: DraftPerson): number {
    return Math.max(0, this.value(person, 'customer') - this.value(person, 'bill')) - this.value(person, 'add');
  }

  protected fileUrl(file: BillingFile): string {
    const draft = this.draft();
    return draft ? this.api.fileUrl(draft.projectId, draft.milestoneId, file.id) : '#';
  }

  protected async upload(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const draft = this.draft();
    input.value = '';
    if (!file || !draft) {
      return;
    }
    this.uploading.set(true);
    this.error.set(null);
    try {
      const added = await this.api.attach(draft.projectId, draft.milestoneId, file);
      this.files.set([...this.files(), added]);
    } catch (error) {
      this.error.set(message(error, 'The file could not be attached.'));
    } finally {
      this.uploading.set(false);
    }
  }

  protected async removeFile(file: BillingFile): Promise<void> {
    const draft = this.draft();
    if (!draft) {
      return;
    }
    try {
      await this.api.removeFile(draft.projectId, draft.milestoneId, file.id);
      this.files.set(this.files().filter((row) => row.id !== file.id));
    } catch (error) {
      this.error.set(message(error, 'The file could not be removed.'));
    }
  }

  protected toggle(person: DraftPerson): void {
    const out = new Set(this.leftOut());
    if (out.has(person.employeeId)) {
      out.delete(person.employeeId);
    } else {
      out.add(person.employeeId);
    }
    this.leftOut.set(out);
  }

  protected bandAmount(people: readonly DraftPerson[]): number {
    return people.filter((person) => !this.isOut(person)).reduce((sum, person) => sum + this.amountOf(person), 0);
  }

  protected link(path: string): string {
    return path.split('?')[0];
  }

  protected query(path: string): Record<string, string> | null {
    const search = path.split('?')[1];
    if (!search) {
      return null;
    }
    const query: Record<string, string> = {};
    new URLSearchParams(search).forEach((value, key) => (query[key] = value));
    return query;
  }

  protected async raise(): Promise<void> {
    const draft = this.draft();
    if (!draft) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      const people: PersonAdjustment[] = this.people()
        .filter((person) => !this.isOut(person))
        .map((person) =>
          person.unit
            ? { employeeId: person.employeeId, units: this.value(person, 'units') }
            : { employeeId: person.employeeId, customerHours: this.value(person, 'customer'), billHours: this.value(person, 'bill'), addHours: this.value(person, 'add') },
        );
      const leftOut = [...new Set([...this.leftOut(), ...this.people().filter((person) => this.isOut(person)).map((person) => person.employeeId)])];
      await this.api.raise({
        projectId: draft.projectId,
        milestoneId: draft.milestoneId,
        leftOut,
        note: this.note().trim() || null,
        people,
        noDocumentReason: this.files().length ? null : this.reason().trim() || null,
      });
      this.done.set('Raised for billing. The billing approvers have been told.');
      await this.load(draft.projectId, draft.milestoneId);
    } catch (error) {
      this.error.set(message(error, 'It could not be raised.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(projectId: string, milestoneId: string): Promise<void> {
    this.error.set(null);
    try {
      const draft = await this.api.draft(projectId, milestoneId);
      this.draft.set(draft);
      this.leftOut.set(new Set(draft.roles.flatMap((role) => role.people).filter((person) => person.leftOut).map((person) => person.employeeId)));
      this.note.set(draft.request?.note ?? '');
      this.reason.set(draft.noDocumentReason ?? '');
      this.files.set(draft.files ?? []);
      this.edits.set(new Map());
    } catch (error) {
      this.error.set(message(error, 'This billing milestone could not be loaded.'));
    }
  }
}

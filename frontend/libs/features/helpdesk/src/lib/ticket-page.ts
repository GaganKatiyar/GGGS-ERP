import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { PermissionStore } from '@gggs/core/permissions';
import { HelpdeskApi } from '@gggs/shared/experience';
import type { HelpdeskCategoryItem, HelpdeskTeamItem, TicketAttachmentItem, TicketPriority, TicketView } from '@gggs/shared/models';
import { TICKET_PRIORITIES } from '@gggs/shared/models';
import { PersonPicker, SHORT_DATE_TIME, SidePanel, Skeleton, dateTime } from '@gggs/shared/ui';
import type { PickedPerson } from '@gggs/shared/ui';
import { ATTACHMENT_TYPES, STATUS_TONE, attachmentProblem, duration, fileSize, initials, isOpen, message, openBlob, slaState, statusLabel, ticketSteps } from './helpdesk-shared';

const CANNED = [
  'Could you share a screenshot of the error and the time it happened?',
  'Access has been granted. Please sign out and sign in again.',
  'We have raised this with the vendor and will update you as soon as we hear back.',
  'This is done. Let us know if anything still looks wrong.',
];

type Action = 'resolve' | 'return' | 'transfer' | 'assign' | 'reopen' | 'decline' | null;

const PANELS: Record<Exclude<Action, null>, { title: string; save: string; danger?: boolean }> = {
  resolve: { title: 'Resolve ticket', save: 'Resolve' },
  return: { title: 'Return to requester', save: 'Return' },
  transfer: { title: 'Transfer ticket', save: 'Transfer' },
  assign: { title: 'Assign ticket', save: 'Assign' },
  reopen: { title: 'Reopen ticket', save: 'Reopen' },
  decline: { title: 'Decline request', save: 'Decline', danger: true },
};

/** One ticket: where it stands, the conversation, and what the helpdesk, the approver or the requester can do next. */
@Component({
  selector: 'gggs-ticket-page',
  imports: [DatePipe, RouterLink, PersonPicker, SidePanel, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./hd-base.css', './hd-ticket.css'],
  template: `
    @if (view(); as v) {
      <p class="tk-crumb"><a [routerLink]="v.isAgent ? '/helpdesk' : '/me/tickets'">{{ v.isAgent ? 'Helpdesk' : 'My tickets' }}</a> / {{ v.ticket.number }}</p>
      <div class="tk">
        <div class="tk-main">
          <section class="hd-panel tk-head">
            <div class="tk-title">
              <div>
                <h1>{{ v.ticket.subject }}</h1>
                <p class="hd-meta">
                  {{ v.ticket.number }} · {{ v.ticket.categoryName }}{{ v.ticket.requestTypeName ? ' / ' + v.ticket.requestTypeName : '' }}
                  · raised by {{ v.ticket.raisedByName ?? v.ticket.requesterName }}{{ v.ticket.raisedByName ? ' for ' + v.ticket.requesterName : '' }} on {{ v.ticket.createdDate | date: 'd MMM, h:mm a' }}{{ v.ticket.isConfidential ? ' · confidential' : '' }}
                </p>
              </div>
              <span [class]="'hd-status hd-status--' + tone[v.ticket.status]">{{ statusLabel(v.ticket.status) }}</span>
            </div>

            <div class="tk-steps">
              @for (step of steps(); track step.label; let first = $first) {
                @if (!first) { <i aria-hidden="true"></i> }
                <span [class]="'tk-step tk-step--' + step.state">{{ step.label }}</span>
              }
            </div>

            @if (v.isApprover) {
              <div class="tk-callout">
                <div><b>{{ v.ticket.requesterName }} needs your approval</b><span class="hd-meta">The team starts once you approve. If you decline, say why; they see your note.</span></div>
                <button type="button" class="btn" (click)="openAction('decline')">Decline</button>
                <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="approve()">Approve</button>
              </div>
            }

            @if (v.isAgent && working()) {
              <div class="tk-actions">
                <button type="button" class="btn btn--primary" (click)="openAction('resolve')">Resolve</button>
                @if (v.ticket.status === 'WaitingOnRequester') {
                  <button type="button" class="btn" (click)="move()">Back to in progress</button>
                } @else {
                  <button type="button" class="btn" (click)="openAction('return')">Return to requester</button>
                }
                @if (v.ticket.assigneeEmployeeId !== me) {
                  <button type="button" class="btn" (click)="takeIt()">Take it</button>
                }
                @if (canManage) {
                  <button type="button" class="btn" (click)="openAction('assign')">Assign</button>
                  <button type="button" class="btn" (click)="openAction('transfer')">Transfer</button>
                }
              </div>
            }

            @if (v.isRequester && v.ticket.status === 'Resolved') {
              <div class="tk-callout">
                <div><b>Did this fix it?</b><span class="hd-meta">The ticket closes by itself after 7 days.</span></div>
                <button type="button" class="btn" (click)="openAction('reopen')">No, reopen</button>
                <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="close()">Yes, close it</button>
              </div>
            }
            @if (v.isRequester && (v.ticket.status === 'Resolved' || v.ticket.status === 'Closed')) {
              <div class="tk-rate" role="group" aria-label="Rate the help">
                <span class="hd-meta">How did we do?</span>
                @for (star of stars; track star) {
                  <button type="button" [class.on]="(v.ticket.satisfactionRating ?? 0) >= star" [attr.aria-label]="star + ' stars'" (click)="rate(star)">★</button>
                }
              </div>
            }

            <div class="tk-sla">
              @for (clock of clocks(); track clock.title) {
                <div><span class="hd-meta">{{ clock.title }}</span><b [class]="'hd-sla hd-sla--' + clock.kind">{{ clock.label }}</b></div>
              }
            </div>
          </section>

          <section class="hd-panel">
            <div class="tk-sec">
              <h2>Request</h2>
              <p class="tk-text">{{ v.description }}</p>
              <dl class="tk-kv">
                @for (field of v.fields ?? []; track field.label) {
                  <dt>{{ field.label }}</dt><dd>{{ field.value }}</dd>
                }
                @if (v.projectName) { <dt>Project</dt><dd>{{ v.projectName }}</dd> }
                @if (v.ticket.approverName) {
                  <dt>Approval</dt>
                  <dd>{{ approvalText(v) }}@if (v.approvalNote) {<span class="hd-meta">"{{ v.approvalNote }}"</span>}</dd>
                }
                @if (v.resolution) { <dt>Resolution</dt><dd>{{ v.resolution }}</dd> }
                <dt>Attachments</dt>
                <dd>
                  <div class="tk-files">
                    @for (file of v.attachments ?? []; track file.id) {
                      <button type="button" class="tk-file" (click)="download(file)">{{ file.fileName }}</button><span class="hd-meta">{{ size(file.sizeBytes) }}</span>
                    } @empty {
                      <span class="hd-meta">None</span>
                    }
                    @if (!closedForGood()) {
                      <label class="btn btn--sm tk-attach">Attach file<input type="file" [accept]="accept" (change)="attach($event)" /></label>
                    }
                  </div>
                </dd>
              </dl>
            </div>

            <div class="tk-sec">
              <div class="tk-sec__head">
                <h2>Conversation</h2>
                @if (v.isAgent) {
                  <div class="hd-seg" role="group" aria-label="Show">
                    @for (option of filters; track option.key) {
                      <button type="button" [attr.aria-pressed]="filter() === option.key" (click)="filter.set(option.key)">{{ option.label }}</button>
                    }
                  </div>
                }
              </div>
              <div>
                @for (comment of comments(); track comment.id) {
                  <div class="tk-msg" [class.tk-msg--note]="comment.isInternal">
                    <header><b>{{ comment.authorName ?? 'Someone' }}</b><span class="hd-meta">{{ comment.createdDate | date: 'd MMM, h:mm a' }}</span>@if (comment.isInternal) {<span class="tk-tag">Only the helpdesk sees this</span>}</header>
                    <p class="tk-text">{{ comment.body }}</p>
                  </div>
                } @empty {
                  <p class="hd-meta">No messages yet.</p>
                }
              </div>
              @if (!closedForGood()) {
                <div class="tk-composer">
                  @if (v.isAgent) {
                    <div class="hd-seg" role="group" aria-label="Message type">
                      <button type="button" [attr.aria-pressed]="!internal()" (click)="internal.set(false)">Reply to requester</button>
                      <button type="button" [attr.aria-pressed]="internal()" (click)="internal.set(true)">Internal note</button>
                    </div>
                  }
                  <textarea rows="3" maxlength="4000" aria-label="Message" [placeholder]="internal() ? 'Only the helpdesk sees internal notes.' : 'Write a reply. It goes by email and in the app.'" [value]="reply()" (input)="reply.set($any($event.target).value)"></textarea>
                  <div class="tk-composer__foot">
                    @if (v.isAgent) {
                      <select aria-label="Canned reply" (change)="useCanned($event)">
                        <option value="">Canned reply</option>
                        @for (text of canned; track text) { <option [value]="text">{{ text }}</option> }
                      </select>
                    } @else {
                      <span></span>
                    }
                    <span class="tk-send">
                      @if (v.isAgent && working() && !internal()) {
                        <label for="tk-then" class="hd-meta">Then</label>
                        <select id="tk-then" [value]="then()" (change)="then.set($any($event.target).value)">
                          <option value="keep">Keep status</option>
                          <option value="wait">Waiting on requester</option>
                          <option value="resolve">Resolved</option>
                        </select>
                      }
                      <button type="button" class="btn btn--primary" [disabled]="!reply().trim() || busy()" (click)="send()">Send</button>
                    </span>
                  </div>
                </div>
              }
            </div>
          </section>
          @if (error()) {
            <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
          }
        </div>

        <aside class="hd-panel tk-side">
          <div class="tk-sec">
            <h2>Details</h2>
            <dl class="tk-kv tk-kv--side">
              <dt>Priority</dt><dd><span [class]="'hd-prio hd-prio--' + v.ticket.priority">{{ v.ticket.priority }}</span></dd>
              <dt>Type</dt><dd>{{ v.ticket.categoryName }}</dd>
              <dt>Sub type</dt><dd>{{ v.ticket.requestTypeName ?? '—' }}</dd>
              <dt>Team</dt><dd>{{ v.ticket.teamName ?? '—' }}</dd>
              <dt>Assigned to</dt>
              <dd>
                @if (v.ticket.assigneeName) {
                  <span class="tk-person"><span class="tk-av">{{ init(v.ticket.assigneeName) }}</span>{{ v.ticket.assigneeName }}</span>
                } @else {
                  <span class="hd-meta">{{ v.ticket.status === 'PendingApproval' ? 'After approval' : 'Not picked up yet' }}</span>
                }
              </dd>
              <dt>Copied in</dt>
              <dd>
                <div class="hd-chips">
                  @for (person of v.cc ?? []; track person.id) {
                    <span class="hd-chip">{{ person.name ?? 'Someone' }}@if (canEditCc()) {<button type="button" [attr.aria-label]="'Remove ' + person.name" (click)="removeCc(person.id)">×</button>}</span>
                  } @empty {
                    <span class="hd-meta">Nobody</span>
                  }
                </div>
                @if (canEditCc()) {
                  <gggs-person-picker [search]="people" class="tk-cc" label="Copy someone in" placeholder="Copy someone in" (picked)="addCc($event.id)" />
                }
              </dd>
            </dl>
          </div>
          @if (v.isAgent && v.requester; as person) {
            <div class="tk-sec">
              <h2>Requester</h2>
              <div class="tk-person"><span class="tk-av">{{ init(person.name) }}</span><div><b>{{ person.name }}</b><span class="hd-meta">{{ person.designation ?? '' }}{{ person.employeeCode ? ' · ' + person.employeeCode : '' }}</span></div></div>
              <dl class="tk-kv tk-kv--side">
                @if (person.email) { <dt>Email</dt><dd>{{ person.email }}</dd> }
                @if (person.managerName) { <dt>Manager</dt><dd>{{ person.managerName }}</dd> }
              </dl>
              @if (v.recentTickets?.length) {
                <p class="hd-meta">Recent tickets</p>
                @for (other of v.recentTickets; track other.id) {
                  <a class="tk-recent" [routerLink]="['/helpdesk/tickets', other.id]">
                    <span [class]="'hd-status hd-status--' + tone[other.status]">{{ statusLabel(other.status) }}</span>
                    <span>{{ other.subject }}</span>
                    <span class="hd-meta">{{ other.createdDate | date: 'd MMM' }}</span>
                  </a>
                }
              }
            </div>
          }
        </aside>
      </div>
    } @else if (!error()) {
      <gggs-skeleton [lines]="10" />
    } @else {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }

    <gggs-side-panel [visible]="!!action()" (visibleChange)="!$event && action.set(null)" [title]="panel()?.title ?? ''" [subtitle]="view()?.ticket?.number ?? ''" [saveLabel]="panel()?.save ?? 'Save'" [danger]="panel()?.danger ?? false" [busy]="busy()" [error]="formError()" [saveDisabled]="needsText() && !text().trim()" (save)="confirm()">
      @switch (action()) {
        @case ('resolve') {
          <label class="field">
            <span class="field__label">What was done <b class="hd-req">*</b></span>
            <textarea rows="5" maxlength="2000" [value]="text()" (input)="text.set($any($event.target).value)"></textarea>
            <span class="field__hint">The requester sees this and can confirm or reopen within 7 days.</span>
          </label>
        }
        @case ('return') {
          <label class="field">
            <span class="field__label">What do you need from them? <b class="hd-req">*</b></span>
            <textarea rows="4" maxlength="2000" placeholder="For example: please confirm your GitHub username" [value]="text()" (input)="text.set($any($event.target).value)"></textarea>
            <span class="field__hint">The resolution clock pauses until they reply.</span>
          </label>
        }
        @case ('reopen') {
          <label class="field">
            <span class="field__label">What is still wrong? <b class="hd-req">*</b></span>
            <textarea rows="4" maxlength="1000" [value]="text()" (input)="text.set($any($event.target).value)"></textarea>
          </label>
        }
        @case ('decline') {
          <label class="field">
            <span class="field__label">Why are you not approving it? <b class="hd-req">*</b></span>
            <textarea rows="4" maxlength="500" [value]="text()" (input)="text.set($any($event.target).value)"></textarea>
            <span class="field__hint">The ticket is cancelled and the requester sees your reason.</span>
          </label>
        }
        @case ('assign') {
          <label class="field">
            <span class="field__label">Team</span>
            <select [value]="teamId()" (change)="teamId.set($any($event.target).value)">
              <option value="">Keep {{ view()?.ticket?.teamName ?? 'no team' }}</option>
              @for (team of teams(); track team.id) { <option [value]="team.id" [selected]="team.id === teamId()">{{ team.name }}</option> }
            </select>
          </label>
          <div class="field">
            <span class="field__label">Person</span>
            @if (assignee(); as person) {
              <span class="hd-chips"><span class="hd-chip">{{ person.name }}<button type="button" aria-label="Clear person" (click)="assignee.set(null)">×</button></span></span>
            } @else {
              <gggs-person-picker [search]="people" label="Person" placeholder="Search by name or code" (picked)="assignee.set($event)" />
            }
            <span class="field__hint">Leave empty to put it in the team queue.</span>
          </div>
        }
        @case ('transfer') {
          <div class="hd-grid2">
            <label class="field">
              <span class="field__label">Type</span>
              <select [value]="typeId()" (change)="typeId.set($any($event.target).value); subId.set('')">
                @for (type of types(); track type.id) { <option [value]="type.id" [selected]="type.id === typeId()">{{ type.name }}</option> }
              </select>
            </label>
            <label class="field">
              <span class="field__label">Sub type</span>
              <select [value]="subId()" (change)="subId.set($any($event.target).value)">
                <option value="">None</option>
                @for (sub of transferSubs(); track sub.id) { <option [value]="sub.id" [selected]="sub.id === subId()">{{ sub.name }}</option> }
              </select>
            </label>
          </div>
          <label class="field">
            <span class="field__label">Priority</span>
            <select [value]="priority()" (change)="priority.set($any($event.target).value)">
              @for (option of priorities; track option) { <option [value]="option" [selected]="option === priority()">{{ option }}</option> }
            </select>
            <span class="field__hint">Moving it re-routes it to the new team and recalculates its targets.</span>
          </label>
        }
      }
    </gggs-side-panel>
  `,
})
export class TicketPage {
  private readonly api = inject(HelpdeskApi);

  protected readonly people = (term: string) => this.api.people(term);

  readonly id = input.required<string>();

  protected readonly me = inject(SessionStore).user()?.employeeId ?? null;
  protected readonly canManage = inject(PermissionStore).has('helpdesk.ticket.manage');
  protected readonly tone = STATUS_TONE;
  protected readonly statusLabel = statusLabel;
  protected readonly init = initials;
  protected readonly size = fileSize;
  protected readonly accept = ATTACHMENT_TYPES;
  protected readonly canned = CANNED;
  protected readonly stars = [1, 2, 3, 4, 5];
  protected readonly priorities = TICKET_PRIORITIES;
  protected readonly filters = [
    { key: 'all', label: 'All' },
    { key: 'replies', label: 'Replies' },
    { key: 'notes', label: 'Internal notes' },
  ] as const;

  protected readonly view = signal<TicketView | null>(null);
  protected readonly types = signal<readonly HelpdeskCategoryItem[]>([]);
  protected readonly teams = signal<readonly HelpdeskTeamItem[]>([]);
  protected readonly filter = signal<'all' | 'replies' | 'notes'>('all');
  protected readonly reply = signal('');
  protected readonly internal = signal(false);
  protected readonly then = signal<'keep' | 'wait' | 'resolve'>('keep');
  protected readonly action = signal<Action>(null);
  protected readonly text = signal('');
  protected readonly assignee = signal<PickedPerson | null>(null);
  protected readonly teamId = signal('');
  protected readonly typeId = signal('');
  protected readonly subId = signal('');
  protected readonly priority = signal<TicketPriority>('Medium');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly panel = computed(() => (this.action() ? PANELS[this.action()!] : null));
  protected readonly needsText = computed(() => ['resolve', 'return', 'reopen', 'decline'].includes(this.action() ?? ''));
  protected readonly steps = computed(() => (this.view() ? ticketSteps(this.view()!.ticket) : []));
  protected readonly working = computed(() => {
    const status = this.view()?.ticket.status;
    return !!status && isOpen(status) && status !== 'PendingApproval';
  });
  protected readonly closedForGood = computed(() => ['Closed', 'Cancelled'].includes(this.view()?.ticket.status ?? ''));
  protected readonly canEditCc = computed(() => !!this.view() && !this.closedForGood() && (this.view()!.isAgent || this.view()!.isRequester));
  protected readonly transferSubs = computed(() => (this.types().find((type) => type.id === this.typeId())?.requestTypes ?? []).filter((sub) => sub.isActive));

  protected readonly comments = computed(() => {
    const all = this.view()?.comments ?? [];
    const filter = this.filter();
    return filter === 'all' ? all : all.filter((comment) => comment.isInternal === (filter === 'notes'));
  });

  /** The clocks in words: first reply, resolution, and whether the clock is running. */
  protected readonly clocks = computed(() => {
    const ticket = this.view()?.ticket;
    if (!ticket) {
      return [];
    }

    const state = slaState(ticket);
    const when = (iso: string) => dateTime(iso, SHORT_DATE_TIME);
    const reply = ticket.firstRespondedAt
      ? { kind: ticket.responseBreached ? 'late' : 'done', label: `${ticket.responseBreached ? 'Missed, answered' : 'Met'} in ${duration(new Date(ticket.firstRespondedAt).getTime() - new Date(ticket.createdDate).getTime())}` }
      : { kind: state.kind, label: `Due ${when(ticket.responseDueAt)}${state.kind === 'late' || state.kind === 'risk' ? ' · ' + state.label.replace(' to reply', ' left') : ''}` };
    const resolution = ticket.resolvedAt
      ? { kind: ticket.resolutionBreached ? 'late' : 'done', label: `${ticket.resolutionBreached ? 'Missed, resolved' : 'Resolved'} ${when(ticket.resolvedAt)}` }
      : { kind: ticket.firstRespondedAt ? state.kind : 'ok', label: `Due ${when(ticket.resolutionDueAt)}${ticket.firstRespondedAt && (state.kind === 'late' || state.kind === 'risk') ? ' · ' + state.label.replace(' to fix', ' left') : ''}` };
    const clock = !isOpen(ticket.status) ? 'Stopped' : ticket.status === 'PendingApproval' ? 'Paused for approval' : ticket.pausedAt ? 'Paused while waiting on the requester' : 'Running';
    return [
      { title: 'First reply', ...reply },
      { title: 'Resolution', ...resolution },
      { title: 'Clock', kind: 'done', label: clock },
    ];
  });

  constructor() {
    effect(() => {
      const id = this.id();
      this.api.ticket(id).then(
        (view) => {
          this.view.set(view);
          if (view.isAgent && !this.types().length) {
            this.api.categories().then((types) => this.types.set(types), () => undefined);
          }
          if (view.isAgent && this.canManage && !this.teams().length) {
            this.api.teams().then((teams) => this.teams.set(teams), () => undefined);
          }
        },
        (error: unknown) => this.error.set(message(error, 'The ticket could not be loaded.')),
      );
    });
  }

  protected approvalText(view: TicketView): string {
    switch (view.ticket.approval) {
      case 'Approved':
        return `Approved by ${view.ticket.approverName}${view.approvalDecidedAt ? ' on ' + new Date(view.approvalDecidedAt).toLocaleDateString(undefined, { day: 'numeric', month: 'short' }) : ''}`;
      case 'Rejected':
        return `Declined by ${view.ticket.approverName}`;
      default:
        return `Waiting for ${view.ticket.approverName}`;
    }
  }

  protected openAction(action: Exclude<Action, null>): void {
    const ticket = this.view()?.ticket;
    this.text.set(action === 'resolve' && this.reply().trim() ? this.reply() : '');
    this.formError.set(null);
    this.assignee.set(ticket?.assigneeEmployeeId ? { id: ticket.assigneeEmployeeId, name: ticket.assigneeName ?? 'Assignee' } : null);
    this.teamId.set('');
    this.typeId.set(ticket?.categoryId ?? '');
    this.subId.set(ticket?.requestTypeId ?? '');
    this.priority.set(ticket?.priority ?? 'Medium');
    this.action.set(action);
  }

  protected confirm(): Promise<void> {
    const id = this.id();
    const text = this.text();
    const work: Record<Exclude<Action, null>, () => Promise<TicketView>> = {
      resolve: () => this.api.status(id, 'Resolved', text),
      return: () => this.api.status(id, 'WaitingOnRequester', null, text),
      reopen: () => this.api.reopen(id, text),
      decline: () => this.api.decide(id, false, text),
      assign: () => this.api.assign(id, this.assignee()?.id ?? null, this.teamId() || null),
      transfer: () => this.api.recategorise(id, this.typeId(), this.priority(), this.subId() || null),
    };
    const action = this.action();
    if (!action) {
      return Promise.resolve();
    }

    return this.run(async () => {
      this.view.set(await work[action]());
      if (action === 'resolve') {
        this.reply.set('');
      }
      this.action.set(null);
    });
  }

  protected useCanned(event: Event): void {
    const select = event.target as HTMLSelectElement;
    if (select.value) {
      this.reply.set(this.reply().trim() ? `${this.reply().trim()}\n\n${select.value}` : select.value);
      select.value = '';
    }
  }

  protected send(): Promise<void> {
    const text = this.reply().trim();
    const then = this.internal() ? 'keep' : this.then();
    return this.run(async () => {
      if (then === 'resolve') {
        this.view.set(await this.api.status(this.id(), 'Resolved', text));
      } else if (then === 'wait') {
        this.view.set(await this.api.status(this.id(), 'WaitingOnRequester', null, text));
      } else {
        this.view.set(await this.api.comment(this.id(), text, this.internal()));
      }

      this.reply.set('');
      this.internal.set(false);
      this.then.set('keep');
    });
  }

  protected move(): Promise<void> {
    return this.run(async () => this.view.set(await this.api.status(this.id(), 'InProgress', null)));
  }

  protected takeIt(): Promise<void> {
    return this.run(async () => this.view.set(await this.api.assign(this.id(), this.me)));
  }

  protected approve(): Promise<void> {
    return this.run(async () => this.view.set(await this.api.decide(this.id(), true, null)));
  }

  protected close(): Promise<void> {
    return this.run(async () => this.view.set(await this.api.close(this.id())));
  }

  protected rate(rating: number): Promise<void> {
    return this.run(async () => this.view.set(await this.api.rate(this.id(), rating, null)));
  }

  protected addCc(employeeId: string): Promise<void> | void {
    const current = (this.view()?.cc ?? []).map((person) => person.id);
    if (current.includes(employeeId)) {
      return;
    }

    return this.run(async () => this.view.set(await this.api.setCc(this.id(), [...current, employeeId])));
  }

  protected removeCc(employeeId: string): Promise<void> {
    const rest = (this.view()?.cc ?? []).map((person) => person.id).filter((id) => id !== employeeId);
    return this.run(async () => this.view.set(await this.api.setCc(this.id(), rest)));
  }

  protected attach(event: Event): Promise<void> | void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) {
      return;
    }

    const problem = attachmentProblem(file);
    if (problem) {
      this.error.set(problem);
      return;
    }

    return this.run(async () => {
      await this.api.attach(this.id(), file);
      this.view.set(await this.api.ticket(this.id()));
    });
  }

  protected download(file: TicketAttachmentItem): Promise<void> {
    return this.run(async () => openBlob(await this.api.attachment(this.id(), file.id), file.fileName));
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    this.error.set(null);
    try {
      await work();
    } catch (error) {
      const text = message(error, 'That did not work.');
      if (this.action()) {
        this.formError.set(text);
      } else {
        this.error.set(text);
      }
    } finally {
      this.busy.set(false);
    }
  }
}

import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RecruitmentApi } from '@gggs/shared/hiring';
import type { ApplicationStage, BulkResult, CandidateSource, DropKind, JobApplicationItem } from '@gggs/shared/models';
import { CANDIDATE_SOURCES, DROP_KINDS, DROP_REASONS, PIPELINE_STAGES, dropReasonLabel, humanize } from '@gggs/shared/models';
import { EmptyState, FormDialog } from '@gggs/shared/ui';
import { STAGE_COLORS, avatarColor, byNeedsAction, dropKindOf, dropStats, dueLabel, dueState, initials, isDropped, lakh, reopensAt, scoreClass } from './pipeline-shared';
import { errorText } from './recruitment-forms';

type View = 'board' | 'list';
type Sort = 'action' | 'match' | 'newest' | 'name';

/** Cards per stage on the board; the rest are a click away in the list. */
export const BOARD_CARDS = 5;
/** Rows per page in the list. */
export const LIST_PAGE = 25;
/** Above this many candidates a requirement opens in the list, unless the user chose a view. */
export const LIST_FROM = 50;
const VIEW_KEY = 'gggs.requirements.view';

const readView = (): View | null => {
  try {
    const saved = localStorage.getItem(VIEW_KEY);
    return saved === 'board' || saved === 'list' ? saved : null;
  } catch {
    return null;
  }
};

const KIND_CLASS: Readonly<Record<DropKind, string>> = {
  RejectedByUs: 'pl__pill pl__pill--danger',
  BackedOut: 'pl__pill pl__pill--warning',
  OfferDeclined: 'pl__pill pl__pill--info',
  NoShow: 'pl__pill pl__pill--muted',
};

/**
 * A requirement's candidates. "pipeline": a board capped at a few cards per stage, or a list with
 * filters, paging and bulk move or reject - so it stays usable with hundreds of candidates.
 * "dropped": everyone taken out of the pipeline, by how they left, how far they got and why, with
 * Reopen.
 */
@Component({
  selector: 'gggs-requirement-pipeline',
  imports: [DatePipe, RouterLink, EmptyState, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (message()) {
      <p class="alert" [class.alert--warning]="messageTone() === 'warning'" [class.alert--success]="messageTone() === 'success'" role="status">
        <span>{{ message() }}</span>
        <button type="button" class="btn btn--link btn--sm" (click)="message.set(null)">Dismiss</button>
      </p>
    }
    @if (error()) {
      <p class="alert alert--danger" role="alert">
        <i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span>
      </p>
    }

    @if (mode() === 'pipeline') {
      <div class="rp__bar">
        <div class="pl__seg" role="group" aria-label="Layout">
          <button type="button" [attr.aria-pressed]="view() === 'board'" (click)="setView('board')"><i class="pi pi-th-large" aria-hidden="true"></i> Board</button>
          <button type="button" [attr.aria-pressed]="view() === 'list'" (click)="setView('list')"><i class="pi pi-list" aria-hidden="true"></i> List</button>
        </div>
        <label class="pl__search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search name, company or title" aria-label="Search candidates" [value]="search()" (input)="search.set($any($event.target).value); page.set(1)" />
        </label>
        <select aria-label="Stage" [value]="stage()" (change)="stage.set($any($event.target).value); page.set(1)">
          <option value="">All stages</option>
          @for (s of stages; track s) {
            <option [value]="s" [selected]="s === stage()">{{ humanize(s) }}</option>
          }
        </select>
        <select aria-label="Match" [value]="match()" (change)="match.set(+$any($event.target).value); page.set(1)">
          <option value="0">All</option>
          <option value="80">Match 80%+</option>
          <option value="60">Match 60%+</option>
        </select>
        <select aria-label="Source" [value]="source()" (change)="source.set($any($event.target).value); page.set(1)">
          <option value="">All</option>
          @for (s of sources; track s) {
            <option [value]="s" [selected]="s === source()">{{ humanize(s) }}</option>
          }
        </select>
        <select aria-label="Notice period" [value]="notice()" (change)="notice.set(+$any($event.target).value); page.set(1)">
          <option value="0">All</option>
          <option value="15">Notice ≤ 15 days</option>
          <option value="30">Notice ≤ 30 days</option>
          <option value="60">Notice ≤ 60 days</option>
        </select>
        @if (view() === 'list') {
          <select aria-label="Sort" [value]="sort()" (change)="sort.set($any($event.target).value)">
            <option value="action">Needs action first</option>
            <option value="match">Best match</option>
            <option value="newest">Newest first</option>
            <option value="name">Name</option>
          </select>
        }
        @if (filtering()) {
          <button type="button" class="btn btn--link btn--sm" (click)="clearFilters()">Clear filters</button>
        }
      </div>

      @if (canManage() && selected().size) {
        <div class="rp__bulk" role="region" aria-label="Selected candidates">
          <strong>{{ selected().size }} selected</strong>
          <select aria-label="Move selected to" [disabled]="busy()" (change)="moveSelected($any($event.target))">
            <option value="">Move to…</option>
            @for (s of movable; track s) {
              <option [value]="s">{{ humanize(s) }}</option>
            }
          </select>
          <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="openReject()">Reject…</button>
          <button type="button" class="btn btn--link btn--sm" (click)="selected.set(empty)">Clear selection</button>
        </div>
      }

      @if (view() === 'board') {
        <div class="pl__board">
          @for (col of columns(); track col.stage) {
            <section class="pl__col" [attr.aria-label]="humanize(col.stage)">
              <div class="pl__col-head">
                <i [style.background]="color(col.stage)"></i>{{ humanize(col.stage) }}<span>{{ col.rows.length }}</span>
              </div>
              @if (col.late) {
                <p class="rp__late">{{ col.late }} need action</p>
              }
              @for (a of col.rows.slice(0, boardCards); track a.id) {
                <a class="pl__ccard" [routerLink]="['/recruitment/applications', a.id]">
                  <span class="pl__ccard-top">
                    <span class="pl__avatar" [style.background]="avatar(a.candidateName)" aria-hidden="true">{{ initials(a.candidateName) }}</span>
                    <span
                      ><strong>{{ a.candidateName }}</strong
                      ><small>{{ a.currentTitle ?? '' }}{{ a.currentCompany ? ' · ' + a.currentCompany : '' }}</small></span
                    >
                    <span class="pl__score" [class]="score(a.matchScore)" title="Match score">{{ a.matchScore }}%</span>
                  </span>
                  <span class="pl__meta">
                    @if (a.experienceYears !== undefined) {
                      <span>{{ a.experienceYears }} yrs</span>
                    }
                    @if (a.noticePeriodDays !== undefined) {
                      <span>{{ a.noticePeriodDays }} days notice</span>
                    }
                    @if (a.source === 'Referral') {
                      <span class="pl__pill pl__pill--info">Referral</span>
                    }
                  </span>
                  @if (a.nextStep && a.nextStepDue) {
                    <span class="pl__next" [class.pl__next--late]="due(a.nextStepDue) === 'late'" [class.pl__next--soon]="due(a.nextStepDue) === 'soon'">
                      <i class="pi pi-clock" aria-hidden="true"></i><span>{{ a.nextStep }} · {{ dueText(a.nextStepDue) }}</span>
                    </span>
                  }
                </a>
              } @empty {
                <p class="pl__col-empty">Nobody here</p>
              }
              @if (col.rows.length > boardCards) {
                <button type="button" class="rp__more" (click)="showAll(col.stage)">Show all {{ col.rows.length }} in the list →</button>
              }
            </section>
          }
        </div>
      } @else {
        <div class="pl__table-wrap">
          <table class="pl__table rp__table">
            <thead>
              <tr>
                @if (canManage()) {
                  <th class="rp__check">
                    <input type="checkbox" aria-label="Select this page" [checked]="pageSelected()" (change)="selectPage($any($event.target).checked)" />
                  </th>
                }
                <th>Candidate</th>
                <th>Stage</th>
                <th>Match</th>
                <th>Experience · notice</th>
                <th>Expected</th>
                <th>Next step</th>
                <th>Source</th>
              </tr>
            </thead>
            <tbody>
              @for (a of pageRows(); track a.id) {
                <tr [class.rp__picked]="selected().has(a.id)">
                  @if (canManage()) {
                    <td class="rp__check">
                      <input type="checkbox" [attr.aria-label]="'Select ' + a.candidateName" [checked]="selected().has(a.id)" (change)="toggle(a.id, $any($event.target).checked)" />
                    </td>
                  }
                  <td>
                    <a class="pl__who" [routerLink]="['/recruitment/applications', a.id]">
                      <span class="pl__avatar" [style.background]="avatar(a.candidateName)" aria-hidden="true">{{ initials(a.candidateName) }}</span>
                      <span
                        ><strong>{{ a.candidateName }}</strong
                        ><span class="pl__muted rp__sub">{{ a.currentTitle ?? '' }}{{ a.currentCompany ? ' · ' + a.currentCompany : '' }}</span></span
                      >
                    </a>
                  </td>
                  <td>
                    <span class="rp__stage"><i [style.background]="color(a.stage)"></i>{{ humanize(a.stage) }}</span
                    ><span class="pl__muted rp__sub">since {{ a.stageChangedDate | date: 'd MMM' }}</span>
                  </td>
                  <td>
                    <span class="pl__score" [class]="score(a.matchScore)">{{ a.matchScore }}%</span>
                  </td>
                  <td>
                    {{ a.experienceYears !== undefined ? a.experienceYears + ' yrs' : '—'
                    }}<span class="pl__muted rp__sub">{{ a.noticePeriodDays !== undefined ? a.noticePeriodDays + ' days notice' : '' }}</span>
                  </td>
                  <td>{{ lakh(a.expectedCtc) || '—' }}</td>
                  <td>
                    @if (a.nextStep && a.nextStepDue) {
                      <span [class.pl__next--late]="due(a.nextStepDue) === 'late'" [class.pl__next--soon]="due(a.nextStepDue) === 'soon'">{{ a.nextStep }}</span>
                      <span class="pl__muted rp__sub">{{ dueText(a.nextStepDue) }}</span>
                    } @else {
                      <span class="pl__muted">—</span>
                    }
                  </td>
                  <td>
                    {{ humanize(a.source) }}<span class="pl__muted rp__sub">{{ a.referrerName ? 'by ' + a.referrerName : '' }}</span>
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td [attr.colspan]="canManage() ? 8 : 7">
                    <gggs-empty-state
                      icon="pi pi-users"
                      title="Nobody matches"
                      [description]="filtering() ? 'Remove a filter or search for something else.' : 'Add a candidate to start the pipeline.'"
                    />
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (filtered().length) {
          <div class="rp__pager">
            <span class="pl__muted">{{ firstRow() }}–{{ lastRow() }} of {{ filtered().length }}</span>
            <button type="button" class="btn btn--sm" [disabled]="page() <= 1" (click)="page.set(page() - 1)">Previous</button>
            <button type="button" class="btn btn--sm" [disabled]="page() >= pages()" (click)="page.set(page() + 1)">Next</button>
          </div>
        }
      }
    } @else {
      <div class="rp__bar">
        <div class="pl__seg" role="group" aria-label="How they left">
          <button type="button" [attr.aria-pressed]="kind() === 'all'" (click)="kind.set('all')">
            All <span class="pl__seg-n">{{ dropped().length }}</span>
          </button>
          @for (k of kinds; track k.key) {
            <button type="button" [attr.aria-pressed]="kind() === k.key" (click)="kind.set(k.key)">
              {{ k.label }}
              <span class="pl__seg-n">{{ kindCount(k.key) }}</span>
            </button>
          }
        </div>
      </div>
      @if (droppedShown().length) {
        <div class="rp__insight">
          <section class="rp__box" aria-label="Where we lose people">
            <h3>Where we lose people</h3>
            @for (row of stats().byStage; track row.stage) {
              <div class="rp__hbar">
                <span>{{ humanize(row.stage) }}</span
                ><span class="rp__track"><i [style.width.%]="share(row.count, stageMax())" [style.background]="color(row.stage)"></i></span><b>{{ row.count }}</b>
              </div>
            }
          </section>
          <section class="rp__box" aria-label="Top reasons">
            <h3>Top reasons</h3>
            @for (row of stats().byReason.slice(0, 6); track row.reason) {
              <div class="rp__hbar">
                <span>{{ row.reason }}</span
                ><span class="rp__track"><i [style.width.%]="share(row.count, reasonMax())"></i></span><b>{{ row.count }}</b>
              </div>
            }
          </section>
        </div>
      }
      <div class="pl__table-wrap">
        <table class="pl__table rp__table">
          <thead>
            <tr>
              <th>Candidate</th>
              <th>Outcome</th>
              <th>How far they got</th>
              <th>Reason</th>
              <th>When</th>
              <th>By</th>
              @if (canManage()) {
                <th><span class="rp__sr">Actions</span></th>
              }
            </tr>
          </thead>
          <tbody>
            @for (a of droppedShown(); track a.id) {
              <tr>
                <td>
                  <a class="pl__who" [routerLink]="['/recruitment/applications', a.id]">
                    <span class="pl__avatar" [style.background]="avatar(a.candidateName)" aria-hidden="true">{{ initials(a.candidateName) }}</span>
                    <strong>{{ a.candidateName }}</strong>
                  </a>
                </td>
                <td>
                  <span [class]="kindClass(a)">{{ kindLabel(a) }}</span>
                </td>
                <td>
                  <span class="rp__trail" role="img" [attr.aria-label]="'Left at ' + humanize(a.leftAt ?? 'Applied')">
                    @for (s of trailStages; track s; let i = $index) {
                      <i [class.rp__trail-on]="i < reached(a)" [class.rp__trail-stop]="i === reached(a)" [style.--c]="color(s)"></i>
                    }
                  </span>
                  <span class="pl__muted">at {{ humanize(a.leftAt ?? 'Applied') }}</span>
                </td>
                <td>
                  @if (a.dropReason) {
                    <span>{{ reasonLabel(a.dropReason) }}</span>
                  }
                  @if (a.rejectionReason && a.rejectionReason !== reasonLabel(a.dropReason)) {
                    <span class="pl__muted rp__sub">{{ a.rejectionReason }}</span>
                  }
                  @if (!a.dropReason && !a.rejectionReason) {
                    <span class="pl__muted">—</span>
                  }
                </td>
                <td class="pl__muted">
                  {{ a.stageChangedDate | date: 'd MMM y' }}
                </td>
                <td class="pl__muted">{{ a.droppedBy ?? '—' }}</td>
                @if (canManage()) {
                  <td>
                    <button type="button" class="btn btn--link btn--sm" [disabled]="busy()" (click)="reopen(a)">Reopen at {{ humanize(reopenStage(a)) }}</button>
                  </td>
                }
              </tr>
            } @empty {
              <tr>
                <td [attr.colspan]="canManage() ? 7 : 6">
                  <gggs-empty-state icon="pi pi-check-circle" title="Nobody dropped" description="Candidates who are rejected, back out, decline the offer or stop responding appear here." />
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }

    <gggs-form-dialog
      [(visible)]="rejectOpen"
      [title]="'Reject ' + selected().size + ' candidate' + (selected().size === 1 ? '' : 's')"
      saveLabel="Reject"
      [busy]="busy()"
      [error]="formError()"
      [saveDisabled]="!reasonCode() && !remarks().trim()"
      (save)="rejectSelected()"
    >
      <label class="field">
        <span class="field__label">Reason</span>
        <select [value]="reasonCode()" (change)="reasonCode.set($any($event.target).value)">
          <option value="">Select</option>
          @for (option of ourReasons; track option.code) {
            <option [value]="option.code" [selected]="option.code === reasonCode()">{{ option.label }}</option>
          }
        </select>
      </label>
      <label class="field">
        <span class="field__label">Remarks{{ reasonCode() ? ' (optional)' : '' }}</span>
        <textarea rows="3" maxlength="500" [value]="remarks()" (input)="remarks.set($any($event.target).value)"></textarea>
      </label>
    </gggs-form-dialog>
  `,
  styleUrls: ['./recruitment.css', './pipeline.css', './lists.css', './requirement-pipeline.css'],
})
export class RequirementPipeline {
  private readonly api = inject(RecruitmentApi);

  readonly applications = input.required<readonly JobApplicationItem[]>();
  readonly canManage = input(false);
  readonly mode = input<'pipeline' | 'dropped'>('pipeline');
  /** The stage filter; the stage strip above sets it too. Any stage filter shows the list. */
  readonly stage = model<ApplicationStage | ''>('');
  /** Something changed on the server (moved, rejected, reopened): reload the applications. */
  readonly changed = output<void>();

  protected readonly humanize = humanize;
  protected readonly initials = initials;
  protected readonly avatar = avatarColor;
  protected readonly score = scoreClass;
  protected readonly due = dueState;
  protected readonly dueText = dueLabel;
  protected readonly lakh = lakh;
  protected readonly reasonLabel = dropReasonLabel;
  protected readonly reopenStage = reopensAt;
  protected readonly color = (stage: string) => STAGE_COLORS[stage] ?? '#7c8796';
  protected readonly boardCards = BOARD_CARDS;
  protected readonly stages: readonly ApplicationStage[] = [...PIPELINE_STAGES, 'Hired'];
  protected readonly trailStages = PIPELINE_STAGES;
  protected readonly movable = PIPELINE_STAGES.filter((stage) => stage !== 'Offer');
  protected readonly sources: readonly CandidateSource[] = CANDIDATE_SOURCES;
  protected readonly kinds = DROP_KINDS;
  protected readonly ourReasons = DROP_REASONS.filter((reason) => reason.by !== 'candidate');
  protected readonly empty: ReadonlySet<string> = new Set();

  private readonly chosenView = signal<View | null>(readView());
  protected readonly search = signal('');
  protected readonly match = signal(0);
  protected readonly source = signal<CandidateSource | ''>('');
  protected readonly notice = signal(0);
  protected readonly sort = signal<Sort>('action');
  protected readonly page = signal(1);
  protected readonly selected = signal<ReadonlySet<string>>(new Set());
  protected readonly kind = signal<DropKind | 'all'>('all');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly messageTone = signal<'success' | 'warning'>('success');
  protected readonly rejectOpen = signal(false);
  protected readonly reasonCode = signal('');
  protected readonly remarks = signal('');
  protected readonly formError = signal<string | null>(null);

  protected readonly active = computed(() => this.applications().filter((a) => !isDropped(a)));
  /** The chosen layout; big pipelines open in the list, and a stage filter always shows the list. */
  protected readonly view = computed<View>(() => (this.stage() ? 'list' : (this.chosenView() ?? (this.active().length > LIST_FROM ? 'list' : 'board'))));
  protected readonly filtering = computed(() => !!(this.search().trim() || this.stage() || this.match() || this.source() || this.notice()));

  protected readonly filtered = computed(() => {
    const term = this.search().trim().toLowerCase();
    const rows = this.active().filter(
      (a) =>
        (!this.stage() || a.stage === this.stage()) &&
        a.matchScore >= this.match() &&
        (!this.source() || a.source === this.source()) &&
        (!this.notice() || (a.noticePeriodDays !== undefined && a.noticePeriodDays <= this.notice())) &&
        (!term || `${a.candidateName} ${a.candidateNumber} ${a.currentCompany ?? ''} ${a.currentTitle ?? ''}`.toLowerCase().includes(term)),
    );
    const order: Record<Sort, (x: JobApplicationItem, y: JobApplicationItem) => number> = {
      action: (x, y) => byNeedsAction(x, y),
      match: (x, y) => y.matchScore - x.matchScore,
      newest: (x, y) => y.appliedDate.localeCompare(x.appliedDate),
      name: (x, y) => x.candidateName.localeCompare(y.candidateName),
    };
    return [...rows].sort(order[this.sort()]);
  });

  protected readonly columns = computed(() =>
    this.stages.map((stage) => {
      const rows = this.filtered()
        .filter((a) => a.stage === stage)
        .sort((x, y) => byNeedsAction(x, y));
      return {
        stage,
        rows,
        late: stage === 'Hired' ? 0 : rows.filter((a) => dueState(a.nextStepDue) === 'late').length,
      };
    }),
  );

  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / LIST_PAGE)));
  private readonly currentPage = computed(() => Math.min(this.page(), this.pages()));
  protected readonly pageRows = computed(() => this.filtered().slice((this.currentPage() - 1) * LIST_PAGE, this.currentPage() * LIST_PAGE));
  protected readonly firstRow = computed(() => (this.currentPage() - 1) * LIST_PAGE + 1);
  protected readonly lastRow = computed(() => Math.min(this.currentPage() * LIST_PAGE, this.filtered().length));
  protected readonly pageSelected = computed(() => this.pageRows().length > 0 && this.pageRows().every((a) => this.selected().has(a.id)));

  protected readonly dropped = computed(() =>
    this.applications()
      .filter(isDropped)
      .sort((x, y) => y.stageChangedDate.localeCompare(x.stageChangedDate)),
  );
  protected readonly droppedShown = computed(() => (this.kind() === 'all' ? this.dropped() : this.dropped().filter((a) => dropKindOf(a) === this.kind())));
  protected readonly stats = computed(() => dropStats(this.droppedShown(), PIPELINE_STAGES, dropReasonLabel));
  protected readonly stageMax = computed(() => Math.max(1, ...this.stats().byStage.map((row) => row.count)));
  protected readonly reasonMax = computed(() => Math.max(1, ...this.stats().byReason.map((row) => row.count)));

  constructor() {
    // A new list of applications (another requirement, or after a change): start the selection over.
    effect(() => {
      this.applications();
      untracked(() => {
        this.selected.set(new Set());
        this.page.set(1);
      });
    });
  }

  protected setView(view: View): void {
    this.chosenView.set(view);
    this.stage.set('');
    try {
      localStorage.setItem(VIEW_KEY, view);
    } catch {
      // The choice just isn't remembered.
    }
  }

  protected showAll(stage: ApplicationStage): void {
    this.stage.set(stage);
    this.page.set(1);
  }

  protected clearFilters(): void {
    this.search.set('');
    this.stage.set('');
    this.match.set(0);
    this.source.set('');
    this.notice.set(0);
    this.page.set(1);
  }

  protected toggle(id: string, on: boolean): void {
    this.selected.update((current) => {
      const next = new Set(current);
      if (on) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  protected selectPage(on: boolean): void {
    this.selected.update((current) => {
      const next = new Set(current);
      for (const a of this.pageRows()) {
        if (on) {
          next.add(a.id);
        } else {
          next.delete(a.id);
        }
      }
      return next;
    });
  }

  protected async moveSelected(select: HTMLSelectElement): Promise<void> {
    const stage = select.value as ApplicationStage | '';
    select.value = '';
    if (!stage) {
      return;
    }
    await this.bulk(
      () => this.api.moveMany([...this.selected()], stage),
      (n) => `Moved ${n} to ${humanize(stage)}.`,
    );
  }

  protected openReject(): void {
    this.reasonCode.set('');
    this.remarks.set('');
    this.formError.set(null);
    this.rejectOpen.set(true);
  }

  protected async rejectSelected(): Promise<void> {
    const ok = await this.bulk(
      () => this.api.dropMany([...this.selected()], 'RejectedByUs', this.reasonCode() || null, this.remarks().trim() || null),
      (n) => `Rejected ${n}.`,
      true,
    );
    if (ok) {
      this.rejectOpen.set(false);
    }
  }

  protected async reopen(a: JobApplicationItem): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.api.reopen(a.id);
      this.messageTone.set('success');
      this.message.set(`${a.candidateName} is back at ${humanize(reopensAt(a))}.`);
      this.changed.emit();
    } catch (error) {
      this.error.set(errorText(error, 'The application could not be reopened.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected kindCount(kind: DropKind): number {
    return this.dropped().filter((a) => dropKindOf(a) === kind).length;
  }

  protected kindLabel(a: JobApplicationItem): string {
    const kind = dropKindOf(a);
    return DROP_KINDS.find((k) => k.key === kind)?.label ?? humanize(kind);
  }

  protected kindClass(a: JobApplicationItem): string {
    return KIND_CLASS[dropKindOf(a)];
  }

  /** Index of the stage it left at, on the trail of open stages. */
  protected reached(a: JobApplicationItem): number {
    return Math.max(0, PIPELINE_STAGES.indexOf(a.leftAt ?? 'Applied'));
  }

  protected share(count: number, max: number): number {
    return (100 * count) / max;
  }

  private async bulk(action: () => Promise<BulkResult>, done: (n: number) => string, inDialog = false): Promise<boolean> {
    this.busy.set(true);
    (inDialog ? this.formError : this.error).set(null);
    try {
      const result = await action();
      const failed = result.failed.map((f) => `${f.candidateName ?? 'One candidate'}: ${f.message}`).join(' · ');
      this.messageTone.set(result.failed.length ? 'warning' : 'success');
      this.message.set(result.failed.length ? `${done(result.done)} ${result.failed.length} could not be changed. ${failed}` : done(result.done));
      this.changed.emit();
      return true;
    } catch (error) {
      (inDialog ? this.formError : this.error).set(errorText(error, 'That did not work.'));
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}

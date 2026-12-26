import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { ApiError } from '@gggs/core/http';
import { CheckInsApi } from '@gggs/shared/delivery';
import type { CheckInReviewList, ProjectCheckInItem, ProjectFit } from '@gggs/shared/models';
import {
  DIMENSIONS,
  type Dimension,
  FITS,
  FIT_HINT,
  FIT_LABEL,
  FIT_TONE,
  MOOD_LABEL,
  RATING_LABEL,
  type ReviewFilter,
  WORKLOAD_LABEL,
  itemKey,
  matchesReview,
  missedCount,
  moodTone,
  periodLabel,
  reviewCounts,
  statusLabel,
  statusTone,
} from './check-ins';

interface ReviewDraft {
  rating: number | null;
  delivery: number | null;
  quality: number | null;
  communication: number | null;
  ownership: number | null;
  fit: ProjectFit | null;
  feedback: string;
  privateNote: string;
}

const EMPTY: ReviewDraft = { rating: null, delivery: null, quality: null, communication: null, ownership: null, fit: null, feedback: '', privateNote: '' };

const RULE_TEXT = { EveryCheckIn: 'every check-in', Weekly: 'once a week', Never: 'never' } as const;

/**
 * Check-in Review: the team's check-ins and the missed ones, newest needing attention first. The reviewer
 * reads each, rates it (or just acknowledges it, where no rating is asked), says how the person fits the
 * project, and leaves feedback for them and a note for managers.
 */
@Component({
  selector: 'gggs-check-in-review-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css', './check-ins.css', './check-in-review.css'],
  template: `
    <div class="s-head">
      <h1>Check-in Review</h1>
      <p class="small muted">Read your team's updates, rate the week and say how each person fits the project.</p>
      <div class="s-pills" role="group" aria-label="At a glance">
        <button type="button" class="s-pill s-pill--info" [attr.aria-pressed]="filter() === 'pending'" (click)="setFilter('pending')"><b>{{ counts().pending }}</b> to review</button>
        <button type="button" class="s-pill s-pill--warn" [attr.aria-pressed]="filter() === 'blockers'" (click)="setFilter('blockers')"><b>{{ counts().blockers }}</b> with blockers</button>
        <button type="button" class="s-pill s-pill--warn" [attr.aria-pressed]="filter() === 'missed'" (click)="setFilter('missed')"><b>{{ counts().missed }}</b> missed</button>
        <button type="button" class="s-pill s-pill--ok" [attr.aria-pressed]="filter() === 'reviewed'" (click)="setFilter('reviewed')"><b>{{ counts().reviewed }}</b> reviewed</button>
      </div>
      @if (list(); as l) {
        <div class="s-end"><span class="xs muted">Rating asked: {{ ruleText[l.ratingRule] }} · last 14 days</span></div>
      }
    </div>

    <section class="s-card">
      <div class="s-bar">
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search person or project" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
        <select aria-label="Project" [value]="project()" (change)="project.set($any($event.target).value); selectedKey.set(null)">
          <option value="">All my projects</option>
          @for (p of list()?.projects ?? []; track p.id) {
            <option [value]="p.id" [selected]="p.id === project()">{{ p.code }} · {{ p.name }}</option>
          }
        </select>
        <div class="s-seg" role="group" aria-label="Status">
          <button type="button" [attr.aria-pressed]="filter() === 'pending'" (click)="setFilter('pending')">To review</button>
          <button type="button" [attr.aria-pressed]="filter() === 'reviewed'" (click)="setFilter('reviewed')">Reviewed</button>
          <button type="button" [attr.aria-pressed]="filter() === 'missed'" (click)="setFilter('missed')">Missed</button>
          <button type="button" [attr.aria-pressed]="filter() === 'all'" (click)="setFilter('all')">All</button>
        </div>
        <span class="xs muted ci-end">{{ shown().length }} {{ shown().length === 1 ? 'check-in' : 'check-ins' }}</span>
      </div>
    </section>

    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }
    @if (notice(); as n) {
      <p class="s-note s-note--ok" role="status">{{ n }}</p>
    }

    @if (!list()) {
      <section class="s-card"><p class="s-empty">{{ error() ? 'Check-ins could not be loaded.' : 'Loading…' }}</p></section>
    } @else {
      <div class="ci-split">
        <section class="s-card">
          <div class="ci-list">
            @for (item of shown(); track key(item)) {
              <button type="button" class="ci-item" [attr.aria-pressed]="isSelected(item)" (click)="select(item)">
                <span class="ci-av">{{ initials(item.employeeName) }}</span>
                <span class="ci-item-body">
                  <span class="ci-item-top"><span>{{ item.employeeName }}</span><span class="b-st b-st--{{ tone(item) }}">{{ label(item) }}</span></span>
                  <span class="xs muted">{{ item.projectCode }} · {{ period(item) }}</span>
                  <span class="ci-row" style="gap: 0.3rem">
                    @if (item.mood) {
                      <span class="b-st b-st--{{ moodTone(item.mood) }}">Feels: {{ moodLabel[item.mood] }}</span>
                    }
                    @if (item.needsHelp) {
                      <span class="b-st b-st--ready">Asked for help</span>
                    } @else if (item.blockers) {
                      <span class="b-st b-st--ready">Blocker</span>
                    }
                    @if (item.late) {
                      <span class="b-st">Late</span>
                    }
                  </span>
                </span>
              </button>
            } @empty {
              <p class="s-empty">Nothing here. Try another status or project.</p>
            }
          </div>
        </section>

        @if (selected(); as c) {
          <section class="s-card s-card--pad">
            <div class="ci-row ci-row--between">
              <div class="ci-row" style="gap: 0.65rem">
                <span class="ci-av ci-av--lg">{{ initials(c.employeeName) }}</span>
                <div>
                  <h2>{{ c.employeeName }}</h2>
                  <p class="xs muted">{{ c.roleName ?? 'Team member' }} · {{ c.projectCode }} · {{ period(c) }}</p>
                </div>
              </div>
              <div class="ci-row">
                @if (c.submittedAt) {
                  <span class="b-st">Sent {{ sentText(c) }}</span>
                }
                <span class="b-st b-st--{{ tone(c) }}">{{ c.status === 'Submitted' ? 'To review' : c.status }}</span>
              </div>
            </div>

            @if (c.status === 'Missed') {
              <p class="s-note s-note--warn">
                <b>No check-in for {{ period(c) }}.</b>
                @if (missed(c) >= list()!.flagAfterMissed) {
                  {{ missed(c) }} missed in the last 14 days; the delivery manager is told after {{ list()!.flagAfterMissed }} in a row.
                } @else {
                  A reminder goes out before the due time.
                }
              </p>
              <div class="ci-row" style="justify-content: flex-end">
                <button type="button" class="btn btn--primary btn--sm" [disabled]="busy()" (click)="remind(c)"><i class="pi pi-bell" aria-hidden="true"></i> Send reminder</button>
              </div>
            } @else {
              <div class="ci-answers">
                <div class="ci-answer"><h3>Done</h3><p>{{ c.done }}</p></div>
                <div class="ci-answer"><h3>Next</h3><p>{{ c.next || '—' }}</p></div>
                <div class="ci-answer" [class.ci-answer--flag]="c.needsHelp"><h3>{{ c.needsHelp ? 'Blockers · asked for your help' : 'Blockers' }}</h3><p>{{ c.blockers || 'None' }}</p></div>
                <div class="ci-answer">
                  <h3>Self-assessment</h3>
                  <p>{{ c.mood ? 'Feels ' + moodLabel[c.mood].toLowerCase() + ' (' + c.mood + '/5)' : 'Not answered' }}@if (c.workload) {. Workload: {{ workloadLabel[c.workload].toLowerCase() }}.}</p>
                </div>
              </div>
            }

            @if (c.status === 'Submitted' && c.canReview) {
              <div class="ci-sep"></div>
              <div class="ci-row ci-row--between">
                <h2>Your review</h2>
                <span class="xs muted">{{ c.ratingRequired ? 'Rating needed for this check-in' : 'Rating optional for this check-in' }}</span>
              </div>
              <div class="ci-q">
                <span class="ci-label">Overall rating for this {{ c.cadence === 'Weekly' || isFriday(c) ? 'week' : 'day' }}</span>
                <div class="ci-row">
                  <div class="ci-stars" role="group" aria-label="Overall rating">
                    @for (n of scale; track n) {
                      <button type="button" class="ci-star" [class.ci-star--on]="(draft().rating ?? 0) >= n" [attr.aria-label]="n + ' out of 5'" [attr.aria-pressed]="draft().rating === n" (click)="set('rating', n)">★</button>
                    }
                  </div>
                  <span class="small"><b>{{ draft().rating ? draft().rating + '/5 · ' + ratingLabel[draft().rating!] : 'Not rated' }}</b></span>
                </div>
              </div>
              <div class="ci-dims">
                @for (d of dimensions; track d.key) {
                  <div class="ci-q">
                    <span class="ci-label">{{ d.label }} <span class="ci-hint">{{ d.hint }}</span></span>
                    <div class="ci-dots" role="group" [attr.aria-label]="d.label">
                      @for (n of scale; track n) {
                        <button type="button" class="ci-dot" [attr.aria-pressed]="draft()[d.key] === n" [attr.aria-label]="d.label + ' ' + n + ' of 5'" (click)="set(d.key, n)">{{ n }}</button>
                      }
                    </div>
                  </div>
                }
              </div>
              @if (list()!.askFit) {
                <div class="ci-q">
                  <span class="ci-label">How does {{ first(c.employeeName) }} fit this project?</span>
                  <div class="ci-fits" role="group" aria-label="Project fit">
                    @for (f of fits; track f) {
                      <button type="button" class="ci-fit" [class.ci-fit--risk]="f === 'NeedsSupport' || f === 'NotAFit'" [attr.aria-pressed]="draft().fit === f" (click)="set('fit', f)">
                        <b>{{ fitLabel[f] }}</b><span>{{ fitHint[f] }}</span>
                      </button>
                    }
                  </div>
                </div>
              }
              <div class="ci-q">
                <label for="ci-feedback">Feedback to {{ first(c.employeeName) }} <span class="ci-hint">{{ list()!.feedbackVisible ? first(c.employeeName) + ' will see this' : 'Kept private by your settings' }}</span></label>
                <textarea id="ci-feedback" rows="2" placeholder="What went well, what to change." [value]="draft().feedback" (input)="set('feedback', $any($event.target).value)"></textarea>
              </div>
              @if (list()!.privateNotes) {
                <div class="ci-q">
                  <label for="ci-note">Private note <span class="ci-hint">Only managers see this</span></label>
                  <textarea id="ci-note" rows="2" placeholder="For resource planning or appraisal." [value]="draft().privateNote" (input)="set('privateNote', $any($event.target).value)"></textarea>
                </div>
              }
              <div class="ci-row" style="justify-content: flex-end">
                @if (formError(); as e) {
                  <span class="s-error" style="margin-inline-end: auto" role="alert">{{ e }}</span>
                }
                @if (!c.ratingRequired) {
                  <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="acknowledge(c)">Acknowledge only</button>
                }
                <button type="button" class="btn btn--primary btn--sm" [disabled]="busy()" (click)="save(c)"><i class="pi pi-check" aria-hidden="true"></i> Save review</button>
              </div>
            } @else if (c.status === 'Submitted') {
              <p class="s-note">This is your own check-in; someone else reviews it.</p>
            }

            @if (c.status === 'Reviewed') {
              <div class="ci-sep"></div>
              <div class="s-note s-note--ok ci-stack" style="gap: 0.3rem">
                <div class="ci-row">
                  <b>{{ c.rating ? 'Rated ' + c.rating + '/5' : 'Acknowledged' }}{{ c.reviewerName ? ' by ' + c.reviewerName : '' }}</b>
                  @if (c.fit) {
                    <span class="b-st b-st--{{ fitTone[c.fit] }}">{{ fitLabel[c.fit] }}</span>
                  }
                  <span class="xs">{{ dims(c) }}</span>
                </div>
                <span>{{ c.feedback || 'No comment.' }}</span>
                @if (c.privateNote) {
                  <span class="xs"><b>Private:</b> {{ c.privateNote }}</span>
                }
              </div>
            }
          </section>
        } @else {
          <section class="s-card"><p class="s-empty">Pick a check-in to read it.</p></section>
        }
      </div>
    }
  `,
})
export class CheckInReviewPage {
  private readonly api = inject(CheckInsApi);

  protected readonly list = signal<CheckInReviewList | null>(null);
  protected readonly filter = signal<ReviewFilter>('pending');
  protected readonly project = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('project') ?? '');
  protected readonly search = signal('');
  protected readonly selectedKey = signal<string | null>(null);
  protected readonly draft = signal<ReviewDraft>({ ...EMPTY });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  protected readonly scale = [1, 2, 3, 4, 5];
  protected readonly dimensions = DIMENSIONS;
  protected readonly fits = FITS;
  protected readonly fitLabel = FIT_LABEL;
  protected readonly fitHint = FIT_HINT;
  protected readonly fitTone = FIT_TONE;
  protected readonly moodLabel = MOOD_LABEL;
  protected readonly ratingLabel = RATING_LABEL;
  protected readonly workloadLabel = WORKLOAD_LABEL;
  protected readonly ruleText = RULE_TEXT;
  protected readonly key = itemKey;
  protected readonly label = statusLabel;
  protected readonly tone = statusTone;
  protected readonly moodTone = moodTone;

  protected readonly counts = computed(() =>
    reviewCounts((this.list()?.items ?? []).filter((item) => matchesReview(item, 'all', this.project(), this.search()))),
  );

  protected readonly shown = computed(() => (this.list()?.items ?? []).filter((item) => matchesReview(item, this.filter(), this.project(), this.search())));

  protected readonly selected = computed(() => {
    const shown = this.shown();
    return shown.find((item) => itemKey(item) === this.selectedKey()) ?? shown[0] ?? null;
  });

  constructor() {
    void this.load();
  }

  protected setFilter(filter: ReviewFilter): void {
    this.filter.set(filter);
    this.selectedKey.set(null);
    this.draft.set({ ...EMPTY });
    this.formError.set(null);
  }

  protected select(item: ProjectCheckInItem): void {
    this.selectedKey.set(itemKey(item));
    this.draft.set({ ...EMPTY });
    this.formError.set(null);
    this.notice.set(null);
  }

  protected set<K extends keyof ReviewDraft>(key: K, value: ReviewDraft[K]): void {
    this.draft.update((draft) => ({ ...draft, [key]: value }));
    this.formError.set(null);
  }

  protected async save(item: ProjectCheckInItem): Promise<void> {
    const draft = this.draft();
    if (item.ratingRequired && !draft.rating) {
      this.formError.set('Give an overall rating.');
      return;
    }
    if (item.ratingRequired && this.list()?.askFit && !draft.fit) {
      this.formError.set(`Say how ${this.first(item.employeeName)} fits the project.`);
      return;
    }
    await this.decide(item, () =>
      this.api.review(item.id ?? '', {
        rating: draft.rating,
        delivery: draft.delivery,
        quality: draft.quality,
        communication: draft.communication,
        ownership: draft.ownership,
        fit: draft.fit,
        feedback: draft.feedback.trim() || null,
        privateNote: draft.privateNote.trim() || null,
      }),
    );
  }

  protected async acknowledge(item: ProjectCheckInItem): Promise<void> {
    const draft = this.draft();
    await this.decide(item, () => this.api.acknowledge(item.id ?? '', { feedback: draft.feedback.trim() || null, privateNote: draft.privateNote.trim() || null }));
  }

  protected async remind(item: ProjectCheckInItem): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.remind({ projectId: item.projectId, employeeId: item.employeeId, periodStart: item.periodStart });
      this.notice.set(`Reminder sent to ${item.employeeName}.`);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The reminder could not be sent.');
    } finally {
      this.busy.set(false);
    }
  }

  protected isSelected(item: ProjectCheckInItem): boolean {
    const selected = this.selected();
    return !!selected && itemKey(selected) === itemKey(item);
  }

  protected period(item: ProjectCheckInItem): string {
    return periodLabel(item.cadence, item.periodStart);
  }

  protected missed(item: ProjectCheckInItem): number {
    return missedCount(this.list()?.items ?? [], item);
  }

  protected isFriday(item: ProjectCheckInItem): boolean {
    return new Date(item.periodStart + 'T00:00:00Z').getUTCDay() === 5;
  }

  protected sentText(item: ProjectCheckInItem): string {
    return new Intl.DateTimeFormat('en-GB', { weekday: 'short', hour: 'numeric', minute: '2-digit' }).format(new Date(item.submittedAt ?? ''));
  }

  protected dims(item: ProjectCheckInItem): string {
    return DIMENSIONS.filter((dimension) => item[dimension.key as Dimension])
      .map((dimension) => `${dimension.label} ${item[dimension.key as Dimension]}`)
      .join(' · ');
  }

  protected initials(name: string): string {
    return name
      .split(' ')
      .filter(Boolean)
      .slice(0, 2)
      .map((word) => word[0])
      .join('')
      .toUpperCase();
  }

  protected first(name: string): string {
    return name.split(' ')[0];
  }

  /** Saves a decision, swaps the row in place and moves on to the next one waiting. */
  private async decide(item: ProjectCheckInItem, call: () => Promise<ProjectCheckInItem>): Promise<void> {
    this.busy.set(true);
    try {
      const saved = await call();
      const next = this.shown().find((other) => other.status === 'Submitted' && itemKey(other) !== itemKey(item));
      this.list.update((list) => (list ? { ...list, items: list.items.map((other) => (itemKey(other) === itemKey(item) ? saved : other)) } : list));
      this.selectedKey.set(next ? itemKey(next) : itemKey(saved));
      this.draft.set({ ...EMPTY });
      this.notice.set(this.list()?.feedbackVisible ? `Review saved. ${this.first(item.employeeName)} can see your feedback.` : 'Review saved.');
    } catch (error) {
      this.formError.set(error instanceof ApiError ? error.message : 'The review could not be saved.');
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      this.list.set(await this.api.reviewList());
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Check-ins could not be loaded.');
    }
  }
}

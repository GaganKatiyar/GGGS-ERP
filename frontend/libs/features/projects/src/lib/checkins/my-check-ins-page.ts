import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ApiError } from '@gggs/core/http';
import { CheckInsApi } from '@gggs/shared/delivery';
import type { CheckInPeriodState, CheckInWorkload, MyCheckInProject, MyCheckInsView, ProjectCheckInItem } from '@gggs/shared/models';
import { DIMENSIONS, FIT_LABEL, FIT_TONE, MOOD_LABEL, WORKLOADS, WORKLOAD_LABEL, bar, dayLabel, moodText, periodLabel, timeText } from './check-ins';

interface Draft {
  done: string;
  next: string;
  blockers: string;
  needsHelp: boolean;
  mood: number | null;
  workload: CheckInWorkload | null;
}

const EMPTY: Draft = { done: '', next: '', blockers: '', needsHelp: false, mood: null, workload: null };

/**
 * My check-ins: for each project the person is on, this day's or week's update - what got done, what's
 * next, what's in the way and how it went - with the last few periods, the reviewer's feedback and a
 * six-week chart of one's own rating against the reviewer's.
 */
@Component({
  selector: 'gggs-my-check-ins-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css', './check-ins.css', './check-in-mine.css'],
  template: `
    <div class="s-head">
      <h1>My check-ins</h1>
      <p class="small muted">Tell your project manager what you did and how it went. It takes about two minutes.</p>
      @if (project(); as p) {
        @if (p.expected) {
          <div class="s-end"><span class="s-pill s-pill--info"><b>{{ p.onTime }}</b> of {{ p.expected }} on time</span></div>
        }
      }
    </div>

    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }

    @if (!view()) {
      <section class="s-card"><p class="s-empty">{{ error() ? 'Check-ins could not be loaded.' : 'Loading…' }}</p></section>
    } @else if (!view()!.projects.length) {
      <section class="s-card"><p class="s-empty">You are not on any project right now, so there is nothing to check in.</p></section>
    } @else {
      <div class="ci-projects" role="group" aria-label="Project">
        @for (p of view()!.projects; track p.projectId) {
          <button type="button" class="ci-project" [attr.aria-pressed]="p.projectId === project()?.projectId" (click)="pick(p.projectId)">
            <b>{{ p.code }}</b>
            <span>{{ p.name }}</span>
            <small>{{ projectMeta(p) }}</small>
          </button>
        }
      </div>

      @if (project(); as p) {
          <div class="ci-grid">
            <section class="s-card s-card--pad">
              <div class="ci-row ci-row--between">
                <div>
                  <h2>{{ p.cadence === 'Daily' ? 'Today' : 'This week' }} · {{ periodText(p) }}</h2>
                  <p class="xs muted">{{ p.code }} · {{ p.name }}@if (p.reviewerName) { · reviewed by {{ p.reviewerName }}}</p>
                </div>
                <div class="ci-row">
                  <span class="b-st b-st--info">{{ p.cadence === 'Daily' ? 'Daily check-in' : 'Weekly check-in' }}</span>
                  <span class="b-st" [class.b-st--ready]="p.pastDue && !p.current">{{ dueText(p) }}</span>
                </div>
              </div>

              <div class="ci-days" [style.--ci-count]="p.periods.length">
                @for (d of p.periods; track d.start) {
                  <div class="ci-day" [class.ci-day--done]="d.state === 'Sent' || d.state === 'Rated' || d.state === 'Seen'" [class.ci-day--missed]="d.state === 'Missed'" [class.ci-day--due]="d.state === 'Due'" [class.ci-day--away]="d.state === 'Away'">
                    <span>{{ p.cadence === 'Daily' ? weekday(d.start) : 'Week' }}</span>
                    <b>{{ day(d.start) }}</b>
                    <small>{{ stateText(d) }}</small>
                  </div>
                }
              </div>

              @if (editing() || !p.current) {
                <div class="ci-q">
                  <label for="ci-done">What did you get done? <span class="ci-hint">Required</span></label>
                  <textarea id="ci-done" rows="3" placeholder="Finished, shipped, fixed or decided. Short points are fine." [value]="draft().done" (input)="set('done', $any($event.target).value)"></textarea>
                </div>
                @if (view()!.questions.next) {
                  <div class="ci-q">
                    <label for="ci-next">What's next?</label>
                    <textarea id="ci-next" rows="2" placeholder="What you plan to work on next." [value]="draft().next" (input)="set('next', $any($event.target).value)"></textarea>
                  </div>
                }
                @if (view()!.questions.blockers) {
                  <div class="ci-q">
                    <label for="ci-blockers">Anything blocking you?</label>
                    <textarea id="ci-blockers" rows="2" placeholder="Leave empty if nothing is in your way." [value]="draft().blockers" (input)="set('blockers', $any($event.target).value)"></textarea>
                    <label class="ci-row small">
                      <span class="s-sw"><input type="checkbox" [checked]="draft().needsHelp" (change)="set('needsHelp', $any($event.target).checked)" /><span></span></span>
                      I need help from my project manager
                    </label>
                  </div>
                }
                @if (view()!.questions.mood) {
                  <div class="ci-q">
                    <span class="ci-label">How do you feel about your work {{ p.cadence === 'Daily' ? 'today' : 'this week' }}? <span class="ci-hint">Required</span></span>
                    <div class="ci-scale" role="group" aria-label="How you feel about your work">
                      @for (n of moods; track n) {
                        <button type="button" class="ci-opt" [class.ci-opt--low]="n <= 2" [attr.aria-pressed]="draft().mood === n" (click)="set('mood', n)">
                          <b>{{ n }}</b><span>{{ moodLabel[n] }}</span>
                        </button>
                      }
                    </div>
                  </div>
                }
                @if (view()!.questions.workload) {
                  <div class="ci-q">
                    <span class="ci-label">How was your workload?</span>
                    <div class="s-seg" role="group" aria-label="Workload">
                      @for (w of workloads; track w) {
                        <button type="button" [attr.aria-pressed]="draft().workload === w" (click)="set('workload', w)">{{ workloadLabel[w] }}</button>
                      }
                    </div>
                  </div>
                }
                <p class="s-note">{{ p.optional ? "For work that belongs to no other project: meetings, admin, learning or time between projects. Check in when it's useful; nothing here is ever overdue." : 'Your check-ins are the record of your work on this project.' }}</p>
                <div class="ci-row" style="justify-content: flex-end">
                  @if (formError(); as e) {
                    <span class="s-error ci-end" style="margin-inline-end: auto; margin-inline-start: 0" role="alert">{{ e }}</span>
                  }
                  @if (editing()) {
                    <button type="button" class="btn btn--sm" (click)="cancel()">Cancel</button>
                  }
                  <button type="button" class="btn btn--primary btn--sm" [disabled]="saving()" (click)="submit(p)">
                    <i class="pi pi-send" aria-hidden="true"></i> {{ p.current ? 'Save changes' : 'Submit check-in' }}
                  </button>
                </div>
              } @else {
                @let c = p.current!;
                <p class="s-note" [class.s-note--ok]="c.status === 'Reviewed'">
                  @if (c.status === 'Reviewed') {
                    <b>Reviewed.</b> {{ c.rating ? (c.reviewerName ?? 'Your reviewer') + ' rated it ' + c.rating + '/5.' : (c.reviewerName ?? 'Your reviewer') + ' has seen it.' }}
                  } @else {
                    <b>Sent.</b> Waiting for {{ p.reviewerName ?? 'your reviewer' }} to review it.
                  }
                </p>
                <div class="ci-answers">
                  <div class="ci-answer"><h3>Done</h3><p>{{ c.done }}</p></div>
                  <div class="ci-answer"><h3>Next</h3><p>{{ c.next || '—' }}</p></div>
                  <div class="ci-answer" [class.ci-answer--flag]="c.needsHelp"><h3>{{ c.needsHelp ? 'Blockers · asked for help' : 'Blockers' }}</h3><p>{{ c.blockers || 'None' }}</p></div>
                  <div class="ci-answer"><h3>How it went</h3><p>{{ moodText(c.mood) }}@if (c.workload) {. Workload: {{ workloadLabel[c.workload].toLowerCase() }}.}</p></div>
                </div>
                @if (c.feedback) {
                  <div class="ci-answer"><h3>Feedback from {{ c.reviewerName ?? 'your reviewer' }}</h3><p>{{ c.feedback }}</p></div>
                }
                @if (c.status === 'Submitted') {
                  <div class="ci-row">
                    <span class="xs muted">You can change it until it's reviewed.</span>
                    <button type="button" class="btn btn--sm ci-end" (click)="edit(c)">Edit check-in</button>
                  </div>
                }
              }
            </section>

            <div class="ci-stack">
              <section class="s-card s-card--pad">
                <div class="ci-row ci-row--between"><h2>Feedback from your reviewers</h2><span class="xs muted">{{ view()!.feedback.length }} reviews</span></div>
                @if (!view()!.feedback.length) {
                  <p class="small muted">No reviews yet.</p>
                }
                @for (f of view()!.feedback; track f.id) {
                  <div class="ci-stack" style="gap: 0.3rem; padding-block-start: 0.5rem; border-block-start: 1px solid var(--gggs-color-border)">
                    <div class="ci-row ci-row--between">
                      <span class="xs"><b>{{ f.projectCode }}</b> · {{ periodOf(f) }}</span>
                      <span class="b-st" [class.b-st--info]="!!f.rating">{{ !view()!.questions.feedbackVisible ? 'Reviewed' : f.rating ? 'Rated ' + f.rating + '/5' : 'Seen' }}</span>
                    </div>
                    @if (f.fit) {
                      <div class="ci-row"><span class="b-st b-st--{{ fitTone[f.fit] }}">{{ fitLabel[f.fit] }}</span><span class="xs muted">{{ dims(f) }}</span></div>
                    }
                    <p class="small">{{ view()!.questions.feedbackVisible ? f.feedback || 'No comment.' : 'Your organisation keeps reviewer feedback private.' }}</p>
                    @if (f.reviewerName) {
                      <span class="xs muted">{{ f.reviewerName }}</span>
                    }
                  </div>
                }
              </section>

              <section class="s-card s-card--pad">
                <div class="ci-row ci-row--between"><h2>How you and your reviewer see it</h2><span class="xs muted">{{ p.code }} · last 6 weeks</span></div>
                <div class="ci-chart">
                  @for (w of p.trend; track w.weekStart) {
                    <div class="ci-week">
                      <div class="ci-bars">
                        <div class="ci-bar" [style.height.px]="bar(w.mood, 84)" [attr.title]="'You: ' + (w.mood ?? '—')"></div>
                        <div class="ci-bar ci-bar--pm" [style.height.px]="bar(w.rating, 84)" [attr.title]="'Reviewer: ' + (w.rating ?? '—')"></div>
                      </div>
                      <small>{{ day(w.weekStart) }}</small>
                    </div>
                  }
                </div>
                <div class="ci-legend"><span><i class="ci-sw"></i>Your satisfaction</span><span><i class="ci-sw ci-sw--pm"></i>Reviewer's rating</span></div>
              </section>
            </div>
          </div>
      }
    }
  `,
})
export class MyCheckInsPage {
  private readonly api = inject(CheckInsApi);

  protected readonly view = signal<MyCheckInsView | null>(null);
  protected readonly selected = signal<string | null>(null);
  protected readonly draft = signal<Draft>({ ...EMPTY });
  protected readonly editing = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly moods = [1, 2, 3, 4, 5];
  protected readonly moodLabel = MOOD_LABEL;
  protected readonly workloads = WORKLOADS;
  protected readonly workloadLabel = WORKLOAD_LABEL;
  protected readonly fitLabel = FIT_LABEL;
  protected readonly fitTone = FIT_TONE;
  protected readonly bar = bar;
  protected readonly moodText = moodText;
  protected readonly day = dayLabel;

  /** The chosen project; first one using check-ins otherwise. */
  protected readonly project = computed<MyCheckInProject | null>(() => {
    const projects = this.view()?.projects ?? [];
    return projects.find((p) => p.projectId === this.selected()) ?? projects[0] ?? null;
  });

  constructor() {
    void this.load();
  }

  protected pick(projectId: string): void {
    this.selected.set(projectId);
    this.editing.set(false);
    this.formError.set(null);
    this.draft.set({ ...EMPTY });
  }

  protected set<K extends keyof Draft>(key: K, value: Draft[K]): void {
    this.draft.update((draft) => ({ ...draft, [key]: value }));
    this.formError.set(null);
  }

  protected edit(current: ProjectCheckInItem): void {
    this.draft.set({
      done: current.done ?? '',
      next: current.next ?? '',
      blockers: current.blockers ?? '',
      needsHelp: current.needsHelp,
      mood: current.mood ?? null,
      workload: current.workload ?? null,
    });
    this.editing.set(true);
  }

  protected cancel(): void {
    this.editing.set(false);
    this.formError.set(null);
  }

  protected async submit(project: MyCheckInProject): Promise<void> {
    const draft = this.draft();
    const questions = this.view()?.questions;
    if (!draft.done.trim()) {
      this.formError.set('Say what you got done.');
      return;
    }
    if (questions?.mood && !draft.mood) {
      this.formError.set('Pick how you feel about your work.');
      return;
    }
    this.saving.set(true);
    try {
      const view = await this.api.submit({
        projectId: project.projectId,
        done: draft.done.trim(),
        next: draft.next.trim() || null,
        blockers: draft.blockers.trim() || null,
        needsHelp: draft.needsHelp,
        mood: draft.mood,
        workload: draft.workload,
      });
      this.view.set(view);
      this.selected.set(project.projectId);
      this.editing.set(false);
      this.draft.set({ ...EMPTY });
    } catch (error) {
      this.formError.set(error instanceof ApiError ? error.message : 'The check-in could not be sent.');
    } finally {
      this.saving.set(false);
    }
  }

  protected projectMeta(project: MyCheckInProject): string {
    const cadence = project.cadence === 'Daily' ? 'Daily' : 'Weekly';
    if (project.current) {
      return `${cadence} · ${project.current.status === 'Reviewed' ? 'Reviewed' : 'Sent, waiting for review'}`;
    }
    if (project.optional) {
      return 'Default project · Optional';
    }
    return `${cadence} · ${project.pastDue ? 'Overdue' : 'Due ' + this.dueShort(project)}`;
  }

  protected periodText(project: MyCheckInProject): string {
    return project.periodStart ? (project.cadence === 'Daily' ? periodLabel('Daily', project.periodStart) : `${dayLabel(project.periodStart)} – ${dayLabel(project.periodEnd ?? project.periodStart)}`) : '';
  }

  protected periodOf(item: ProjectCheckInItem): string {
    return periodLabel(item.cadence, item.periodStart);
  }

  protected dueText(project: MyCheckInProject): string {
    if (project.optional) {
      return project.current ? 'Sent' : 'Optional';
    }
    if (project.current) {
      return project.current.late ? 'Sent late' : 'Sent on time';
    }
    return project.pastDue ? 'Overdue' : 'Due ' + this.dueShort(project);
  }

  protected weekday(iso: string): string {
    return periodLabel('Daily', iso).split(' ')[0];
  }

  protected stateText(period: CheckInPeriodState): string {
    switch (period.state) {
      case 'Sent':
        return 'Sent';
      case 'Rated':
        return period.rating ? `Rated ${period.rating}/5` : 'Reviewed';
      case 'Seen':
        return 'Seen';
      case 'Missed':
        return 'Missed';
      case 'Due':
        return 'Due';
      case 'Away':
        return 'Away';
      default:
        return '—';
    }
  }

  protected dims(item: ProjectCheckInItem): string {
    return DIMENSIONS.filter((dimension) => item[dimension.key])
      .map((dimension) => `${dimension.label} ${item[dimension.key]}`)
      .join(' · ');
  }

  private dueShort(project: MyCheckInProject): string {
    if (!project.dueAt) {
      return '';
    }
    const date = project.dueAt.slice(0, 10);
    const time = timeText(project.dueAt.slice(11, 19));
    return date === project.periodStart && project.cadence === 'Daily' ? `by ${time}` : `${periodLabel('Daily', date)}, ${time}`;
  }

  private async load(): Promise<void> {
    try {
      this.view.set(await this.api.mine());
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Check-ins could not be loaded.');
    }
  }
}

import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ApiError } from '@gggs/core/http';
import { CheckInsApi } from '@gggs/shared/delivery';
import type { CheckInCadence, CheckInRules, CheckInSettingsView, ProjectCheckInRow } from '@gggs/shared/models';

const QUESTIONS: readonly { readonly key: 'askNext' | 'askBlockers' | 'askMood' | 'askWorkload'; readonly label: string; readonly text: string }[] = [
  { key: 'askNext', label: "What's next?", text: 'Helps the reviewer plan the coming days.' },
  { key: 'askBlockers', label: 'Anything blocking you?', text: 'With an "I need help" switch.' },
  { key: 'askMood', label: 'How do you feel about your work? (1–5)', text: 'Self-assessment, compared with the reviewer rating.' },
  { key: 'askWorkload', label: 'How was your workload?', text: 'Too light, about right or too much: an early warning for burnout.' },
];

/**
 * Settings › Check-in settings: how project check-ins run - daily or weekly for the organisation and, where
 * allowed, for each project; when they are due; what is asked; and how they are reminded and reviewed.
 */
@Component({
  selector: 'gggs-activity-tracking-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css', './check-ins.css', './check-in-admin.css'],
  template: `
    <div class="s-head">
      <h1>Check-in settings</h1>
      <p class="small muted">How project check-ins run: how often, when they are due, what is asked and how they are reviewed.</p>
      <div class="s-end">
        @if (dirty()) {
          <span class="xs muted">Unsaved changes</span>
          <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="reset()">Undo</button>
        }
        <button type="button" class="btn btn--primary btn--sm" [disabled]="busy() || !dirty()" (click)="save()"><i class="pi pi-check" aria-hidden="true"></i> Save settings</button>
      </div>
    </div>

    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }
    @if (notice(); as n) {
      <p class="s-note s-note--ok" role="status">{{ n }}</p>
    }

    @if (rules(); as r) {
      <div class="ci-grid">
        <section class="s-card s-card--pad">
          <h2>Check-in rules</h2>
          <div>
            <div class="ci-set">
              <div><b class="small">How often</b><span>For every project, unless it picks its own below.</span></div>
              <div class="s-seg" role="group" aria-label="How often">
                <button type="button" [attr.aria-pressed]="r.defaultCadence === 'Daily'" (click)="patch({ defaultCadence: 'Daily' })">Daily</button>
                <button type="button" [attr.aria-pressed]="r.defaultCadence === 'Weekly'" (click)="patch({ defaultCadence: 'Weekly' })">Weekly</button>
              </div>
            </div>
            <div class="ci-set">
              <div><b class="small">Due</b><span>Weekly check-ins on this day; daily ones the same day. Both by this time.</span></div>
              <div class="ci-row">
                <select aria-label="Weekly due day" [value]="r.weeklyDueDay" (change)="patch({ weeklyDueDay: $any($event.target).value })">
                  <option value="Thursday">Thursday</option>
                  <option value="Friday">Friday</option>
                  <option value="Saturday">Saturday</option>
                  <option value="Monday">Next Monday</option>
                </select>
                <select aria-label="Due time" [value]="r.dueTime.slice(0, 5)" (change)="patch({ dueTime: $any($event.target).value + ':00' })">
                  @for (t of times; track t.value) {
                    <option [value]="t.value" [selected]="t.value === r.dueTime.slice(0, 5)">by {{ t.label }}</option>
                  }
                </select>
              </div>
            </div>
            <div class="ci-set">
              <div><b class="small">Reminder</b><span>In-app and email, if nothing is sent yet.</span></div>
              <select aria-label="Reminder" [value]="r.reminderHoursBefore" (change)="patch({ reminderHoursBefore: num($any($event.target).value) })">
                <option [value]="0" [selected]="0 === r.reminderHoursBefore">No reminder</option>
                <option [value]="1" [selected]="1 === r.reminderHoursBefore">1 hour before</option>
                <option [value]="2" [selected]="2 === r.reminderHoursBefore">2 hours before</option>
                <option [value]="4" [selected]="4 === r.reminderHoursBefore">4 hours before</option>
              </select>
            </div>
            <div class="ci-set">
              <div><b class="small">Flag missed check-ins</b><span>Tell the delivery manager (or project manager) after this many in a row.</span></div>
              <select aria-label="Missed in a row" [value]="r.flagAfterMissed" (change)="patch({ flagAfterMissed: num($any($event.target).value) })">
                <option [value]="2" [selected]="2 === r.flagAfterMissed">2 missed</option>
                <option [value]="3" [selected]="3 === r.flagAfterMissed">3 missed</option>
                <option [value]="5" [selected]="5 === r.flagAfterMissed">5 missed</option>
              </select>
            </div>
            <div class="ci-set">
              <div><b class="small">Projects can choose daily or weekly</b><span>Off: every project follows the setting above.</span></div>
              <label class="s-sw"><input type="checkbox" aria-label="Projects can choose daily or weekly" [checked]="r.projectsCanOverride" (change)="patch({ projectsCanOverride: $any($event.target).checked })" /><span></span></label>
            </div>
          </div>
        </section>

        <section class="s-card s-card--pad">
          <h2>Questions people answer</h2>
          <div>
            <div class="ci-set">
              <div><b class="small">What did you get done?</b><span>Always asked.</span></div>
              <label class="s-sw"><input type="checkbox" aria-label="What did you get done?" checked disabled /><span></span></label>
            </div>
            @for (q of questions; track q.key) {
              <div class="ci-set">
                <div><b class="small">{{ q.label }}</b><span>{{ q.text }}</span></div>
                <label class="s-sw"><input type="checkbox" [attr.aria-label]="q.label" [checked]="r[q.key]" (change)="toggle(q.key, $any($event.target).checked)" /><span></span></label>
              </div>
            }
          </div>
        </section>
      </div>

      <section class="s-card s-card--pad">
        <div><h2>Review and rating</h2><p class="xs muted">How check-ins are reviewed.</p></div>
        <div>
          <div class="ci-set">
            <div><b class="small">Who reviews</b><span>Gets the review list and the reminders. Falls back to the project manager.</span></div>
            <select aria-label="Who reviews" [value]="r.reviewer" (change)="patch({ reviewer: $any($event.target).value })">
              <option value="ProjectManager">Project manager</option>
              <option value="DeliveryManager">Delivery manager</option>
              <option value="ReportingManager">Reporting manager</option>
            </select>
          </div>
          <div class="ci-set">
            <div><b class="small">Review within</b><span>The reviewer is reminded each morning after this.</span></div>
            <select aria-label="Review within" [value]="r.reviewWithinDays" (change)="patch({ reviewWithinDays: num($any($event.target).value) })">
              <option [value]="1" [selected]="1 === r.reviewWithinDays">1 day</option>
              <option [value]="2" [selected]="2 === r.reviewWithinDays">2 days</option>
              <option [value]="5" [selected]="5 === r.reviewWithinDays">5 days</option>
            </select>
          </div>
          <div class="ci-set">
            <div><b class="small">Ask for a rating</b><span>{{ ratingNote() }}</span></div>
            <div class="s-seg" role="group" aria-label="Ask for a rating">
              <button type="button" [attr.aria-pressed]="r.ratingRule === 'EveryCheckIn'" (click)="patch({ ratingRule: 'EveryCheckIn' })">Every check-in</button>
              <button type="button" [attr.aria-pressed]="r.ratingRule === 'Weekly'" (click)="patch({ ratingRule: 'Weekly' })">Once a week</button>
              <button type="button" [attr.aria-pressed]="r.ratingRule === 'Never'" (click)="patch({ ratingRule: 'Never' })">Never</button>
            </div>
          </div>
          <div class="ci-set">
            <div><b class="small">Ask how the person fits the project</b><span>Strong fit, Good fit, Needs support or Not a fit.</span></div>
            <label class="s-sw"><input type="checkbox" aria-label="Ask how the person fits the project" [checked]="r.askFit" (change)="patch({ askFit: $any($event.target).checked })" /><span></span></label>
          </div>
          <div class="ci-set">
            <div><b class="small">People see their rating and feedback</b><span>Off: they only see that it was reviewed.</span></div>
            <label class="s-sw"><input type="checkbox" aria-label="People see their rating and feedback" [checked]="r.feedbackVisible" (change)="patch({ feedbackVisible: $any($event.target).checked })" /><span></span></label>
          </div>
          <div class="ci-set">
            <div><b class="small">Private notes for managers</b><span>Never shown to the person.</span></div>
            <label class="s-sw"><input type="checkbox" aria-label="Private notes for managers" [checked]="r.privateNotes" (change)="patch({ privateNotes: $any($event.target).checked })" /><span></span></label>
          </div>
        </div>
      </section>

      <section class="s-card">
        <div class="s-bar">
          <div>
            <h2>Project settings</h2>
            <p class="xs muted">{{ r.projectsCanOverride ? 'Changes here save at once.' : 'Turned off above: every project follows the organisation setting.' }}</p>
          </div>
          <label class="s-search ci-end">
            <i class="pi pi-search" aria-hidden="true"></i>
            <input type="search" placeholder="Search project" aria-label="Search project" [value]="search()" (input)="search.set($any($event.target).value)" />
          </label>
        </div>
        <div class="s-scroll">
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" style="width: 30%">Project</th>
                <th scope="col" class="h-md" style="width: 14%">Billing</th>
                <th scope="col" style="width: 20%">Check-ins</th>
                <th scope="col" class="h-md">Project manager</th>
              </tr>
            </thead>
            <tbody>
              @for (p of projects(); track p.projectId) {
                <tr>
                  <td><span class="s-two"><b>{{ p.code }}</b> · {{ p.name }}</span><span class="s-two xs muted">{{ p.customerName ?? 'Internal' }}</span></td>
                  <td class="h-md small">{{ billing(p.billingType) }}</td>
                  <td>
                    <select aria-label="Check-in frequency" [value]="r.projectsCanOverride ? p.cadence ?? '' : ''" [disabled]="!r.projectsCanOverride || busy()" (change)="setProject(p, $any($event.target).value || null)">
                      <option value="">Default ({{ r.defaultCadence }})</option>
                      <option value="Daily">Daily</option>
                      <option value="Weekly">Weekly</option>
                    </select>
                  </td>
                  <td class="h-md small">{{ p.projectManagerName ?? '—' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="4"><p class="s-empty">No open projects{{ search() ? ' match' : '' }}.</p></td></tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    } @else {
      <section class="s-card"><p class="s-empty">{{ error() ? 'Settings could not be loaded.' : 'Loading…' }}</p></section>
    }
  `,
})
export class ActivityTrackingPage {
  private readonly api = inject(CheckInsApi);

  protected readonly view = signal<CheckInSettingsView | null>(null);
  protected readonly rules = signal<CheckInRules | null>(null);
  protected readonly search = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  protected readonly questions = QUESTIONS;
  protected readonly times = [16, 17, 18, 19, 20].map((hour) => ({ value: `${hour}:00`, label: `${hour - 12}:00 PM` }));

  protected readonly dirty = computed(() => {
    const saved = this.view()?.rules;
    const rules = this.rules();
    return !!saved && !!rules && JSON.stringify(saved) !== JSON.stringify(rules);
  });

  protected readonly projects = computed(() => {
    const term = this.search().trim().toLowerCase();
    return (this.view()?.projects ?? []).filter((p) => !term || `${p.code} ${p.name} ${p.customerName ?? ''}`.toLowerCase().includes(term));
  });

  protected readonly ratingNote = computed(() => {
    switch (this.rules()?.ratingRule) {
      case 'EveryCheckIn':
        return 'Every check-in needs a rating before it counts as reviewed.';
      case 'Never':
        return 'Reviewers acknowledge check-ins without rating them.';
      default:
        return 'Weekly check-ins, and the Friday check-in of daily ones. Other days are just acknowledged.';
    }
  });

  constructor() {
    void this.load();
  }

  protected patch(change: Partial<CheckInRules>): void {
    this.rules.update((rules) => (rules ? { ...rules, ...change } : rules));
    this.notice.set(null);
  }

  protected toggle(key: (typeof QUESTIONS)[number]['key'], on: boolean): void {
    this.patch({ [key]: on });
  }

  protected num(value: string): number {
    return Number(value);
  }

  protected reset(): void {
    this.rules.set(this.view()?.rules ?? null);
  }

  protected billing(type: string): string {
    return type.replace(/([a-z])([A-Z])/g, '$1 $2').replace('And', '&');
  }

  protected async save(): Promise<void> {
    const rules = this.rules();
    if (!rules) {
      return;
    }
    await this.run(async () => {
      const view = await this.api.saveSettings(rules);
      this.view.set(view);
      this.rules.set(view.rules);
      this.notice.set('Settings saved.');
    });
  }

  protected async setProject(project: ProjectCheckInRow, cadence: CheckInCadence | null): Promise<void> {
    await this.run(async () => {
      const view = await this.api.setProjectCadence(project.projectId, cadence);
      this.view.update((current) => (current ? { ...current, projects: view.projects } : view));
      const now = view.projects.find((row) => row.projectId === project.projectId)?.effectiveCadence ?? 'Weekly';
      this.notice.set(`${project.code} now checks in ${now === 'Daily' ? 'daily' : 'weekly'}.`);
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The change could not be saved.');
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      const view = await this.api.settings();
      this.view.set(view);
      this.rules.set(view.rules);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Settings could not be loaded.');
    }
  }
}

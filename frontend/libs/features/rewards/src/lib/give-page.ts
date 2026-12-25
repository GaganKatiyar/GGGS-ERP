import { ChangeDetectionStrategy, Component, ElementRef, ViewEncapsulation, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { OrganisationStore } from '@gggs/core/tenant';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { RewardsApi } from '@gggs/shared/experience';
import type { GiveOptions, RecognitionItem, RecognitionTypeItem } from '@gggs/shared/models';
import { RewardArt, coinHtml, medalSvg } from './art/reward-art';
import { burstFrom } from './art/confetti';
import { EMBLEM_LABEL, RewardAvatar, TIER_LABEL, errorText } from './rewards-shared';

const PROMPTS = ['Thank you for stepping in when', 'Because of you, the client', 'You made the team better by'];

/**
 * Giving a star in three steps: who, which medal (peer medals from one's monthly allowance, manager
 * medals for one's own team), and a message, with the medal and its engraved back in a live preview.
 */
@Component({
  selector: 'gggs-give-page',
  imports: [FormsModule, RouterLink, EmployeeSelect, RewardArt, RewardAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-give.css', './styles/sr-overlay.css'],
  template: `
    <div class="sr">
      @if (sent(); as done) {
        <div class="sr-sent">
          <span #sentMedal [gggsRewardArt]="sentArt()"></span>
          <h2>{{ done.status === 'Pending' ? 'Sent for approval' : 'Your star is on its way' }}</h2>
          <p>
            @if (done.status === 'Pending') {
              HR will review the {{ done.typeName }} for {{ done.recipientName }}. They'll unbox it the moment it's approved.
            } @else {
              {{ done.recipientName }} will unbox a {{ done.typeName }} medal{{ done.isPublic ? ', and it is already on the Wall of Fame' : '' }}.
            }
          </p>
          <div class="sr-acts" style="justify-content: center; margin: 22px 0 0">
            <button type="button" class="sr-btn sr-btn--ghost" (click)="reset()">Give another</button>
            @if (done.status !== 'Pending' && done.isPublic) {
              <a class="sr-btn sr-btn--gold" routerLink="/me/rewards" [queryParams]="{ fresh: done.id }">See it on the wall</a>
            }
          </div>
        </div>
      } @else {
        <div class="sr-head">
          <div>
            <span class="sr-eyebrow"><i></i>Recognition</span>
            <h2>Give a star</h2>
            <p>Tell a colleague their work was noticed. Peer medals come from your monthly allowance; manager medals from your department's budget.</p>
          </div>
        </div>
        <div class="sr-give">
          <section class="sr-card sr-panel">
            <ol class="sr-steps" style="list-style: none; padding: 0; margin: 0 0 18px">
              @for (step of steps; track step.n) {
                <li class="sr-step" [class.sr-step--on]="stepNo() === step.n" [class.sr-step--done]="stepNo() > step.n" [attr.aria-current]="stepNo() === step.n ? 'step' : null"><i>{{ stepNo() > step.n ? '✓' : step.n }}</i>{{ step.label }}</li>
              }
            </ol>

            @switch (stepNo()) {
              @case (1) {
                <label class="field">
                  <span class="field__label">Who do you want to recognise?</span>
                  <gggs-employee-select everyone [ngModel]="recipientId()" (ngModelChange)="pick($event)" />
                </label>
                @if (options()?.recipient; as person) {
                  <div class="sr-recipient">
                    <gggs-sr-avatar [name]="person.name" [size]="44" />
                    <span><b>{{ person.name }}</b><span>{{ recipientRole() }}</span></span>
                    @if (person.isMyReport) {
                      <span class="sr-team">Your team</span>
                    }
                  </div>
                }
              }
              @case (2) {
                <p class="sr-group" style="margin-top: 0"><b>From your monthly allowance.</b> {{ options()?.allowanceLeft ?? 0 }} of {{ options()?.allowance ?? 0 }} points left to give this month.</p>
                <div class="sr-picks">
                  @for (pick of peerPicks(); track pick.type.id) {
                    <button type="button" class="sr-pick" [class.sr-pick--on]="typeId() === pick.type.id" [disabled]="!!pick.locked" [attr.aria-pressed]="typeId() === pick.type.id" (click)="typeId.set(pick.type.id)">
                      <span [gggsRewardArt]="pick.art"></span>
                      <span><b>{{ pick.type.name }}</b><span>{{ pick.look }}</span><span class="sr-pts">{{ pick.type.points }} points</span>@if (pick.locked) {<span>{{ pick.locked }}</span>}</span>
                    </button>
                  }
                </div>
                @if (managerPicks().length) {
                  <p class="sr-group"><b>As their manager.</b> Paid from the department's budget, for your own team.</p>
                  <div class="sr-picks">
                    @for (pick of managerPicks(); track pick.type.id) {
                      <button type="button" class="sr-pick" [class.sr-pick--on]="typeId() === pick.type.id" [disabled]="!!pick.locked" [attr.aria-pressed]="typeId() === pick.type.id" (click)="typeId.set(pick.type.id)">
                        <span [gggsRewardArt]="pick.art"></span>
                        <span>
                          <b>{{ pick.type.name }}</b><span>{{ pick.look }}</span>
                          <span class="sr-pts">{{ pick.type.points }} points{{ pick.type.cashAmount ? ' + ' + pick.type.cashAmount + ' cash' : '' }}</span>
                          @if (pick.locked) {
                            <span>{{ pick.locked }}</span>
                          } @else if (pick.type.requiresApproval) {
                            <span>Goes to HR for approval</span>
                          }
                        </span>
                      </button>
                    }
                  </div>
                }
              }
              @default {
                <label class="field">
                  <span class="field__label">Tell {{ firstName() }} what they did and why it mattered</span>
                  <textarea #messageBox rows="5" maxlength="1000" placeholder="Be specific: what happened, and what it made possible." [value]="message()" (input)="message.set($any($event.target).value)"></textarea>
                  <span class="field__hint">{{ message().length }} of 1,000 characters</span>
                </label>
                <div class="sr-prompts">
                  @for (prompt of prompts; track prompt) {
                    <button type="button" class="sr-prompt" (click)="usePrompt(prompt)">{{ prompt }}…</button>
                  }
                </div>
                <label class="sr-check" style="margin-top: 16px"><input type="checkbox" [checked]="isPublic()" (change)="isPublic.set($any($event.target).checked)" /> Show it on the Wall of Fame</label>
                @if (type()?.requiresApproval) {
                  <p class="sr-tag" style="margin-top: 14px; padding: 10px 12px; line-height: 1.4">HR approves a {{ type()!.name }} before it reaches {{ firstName() }}.{{ type()!.cashAmount ? ' The cash is paid with the next payroll once approved.' : '' }}</p>
                }
              }
            }

            @if (error()) {
              <p class="alert alert--danger" role="alert" style="margin-top: 16px">{{ error() }}</p>
            }
            <div class="sr-give-foot">
              @if (stepNo() > 1) {
                <button type="button" class="sr-btn sr-btn--ghost" (click)="stepNo.set(stepNo() - 1)">Back</button>
              }
              @if (stepNo() < 3) {
                <button type="button" class="sr-btn sr-btn--red" [disabled]="!canNext()" (click)="stepNo.set(stepNo() + 1)">Next</button>
              } @else {
                <button type="button" class="sr-btn sr-btn--gold" [disabled]="!message().trim() || busy()" (click)="send()">{{ busy() ? 'Sending…' : type()?.requiresApproval ? 'Send for approval' : 'Send the star' }}</button>
              }
            </div>
          </section>

          <aside class="sr-preview" [class.sr-preview--flipped]="flipped()" aria-label="Preview">
            <span class="sr-eyebrow"><i></i>Preview</span>
            @if (previewArt(); as art) {
              <div class="sr-preview__stage" [gggsRewardArt]="art"></div>
              <button type="button" class="sr-btn sr-btn--ghost sr-btn--sm" (click)="flipped.set(!flipped())">{{ flipped() ? 'Show the front' : 'See the engraving' }}</button>
            } @else {
              <div class="sr-preview__empty">{{ options()?.recipient ? 'Pick a medal to see it here' : 'Pick a colleague to start' }}</div>
            }
            <div class="sr-lines">
              <div><span>To</span><b>{{ options()?.recipient?.name ?? 'Not chosen' }}</b></div>
              <div><span>Medal</span><b>{{ type() ? tierName() + ' · ' + type()!.name : 'Not chosen' }}</b></div>
              <div><span>Points</span><b>{{ type()?.points ?? 0 }}</b></div>
              <div><span>Paid from</span><b>{{ type() ? (type()!.kind === 'Peer' ? 'Your allowance' : 'Department budget') : '-' }}</b></div>
            </div>
            @if (options(); as o) {
              <div style="margin-top: 14px; text-align: left">
                <div style="display: flex; justify-content: space-between; font-size: 12.5px; font-weight: 700"><span>Left to give this month</span><span>{{ o.allowanceLeft }} of {{ o.allowance }}</span></div>
                <div class="sr-bar" style="margin-top: 6px"><i [style.width.%]="o.allowance ? (o.allowanceLeft / o.allowance) * 100 : 0"></i></div>
              </div>
            }
          </aside>
        </div>
      }
    </div>
  `,
})
export class GivePage {
  private readonly api = inject(RewardsApi);
  private readonly company = inject(OrganisationStore).name;

  protected readonly steps = [
    { n: 1, label: 'Who' },
    { n: 2, label: 'Which medal' },
    { n: 3, label: 'Your message' },
  ];
  protected readonly prompts = PROMPTS;
  protected readonly stepNo = signal(1);
  protected readonly recipientId = signal<string | null>(null);
  protected readonly options = signal<GiveOptions | null>(null);
  protected readonly typeId = signal<string | null>(null);
  protected readonly message = signal('');
  protected readonly isPublic = signal(true);
  protected readonly flipped = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly sent = signal<RecognitionItem | null>(null);
  private readonly messageBox = viewChild<ElementRef<HTMLTextAreaElement>>('messageBox');
  private readonly sentMedal = viewChild<ElementRef<HTMLElement>>('sentMedal');

  private readonly picks = computed(() =>
    (this.options()?.types ?? []).map(({ type, locked }) => ({
      type,
      locked: this.options()?.recipient ? (locked ?? null) : null,
      art: medalSvg({ tier: type.look.tier, emblem: type.look.emblem, ribbon: false, shine: false }),
      look: `${TIER_LABEL[type.look.tier]} · ${EMBLEM_LABEL[type.look.emblem]}`,
    })),
  );
  protected readonly peerPicks = computed(() => this.picks().filter((pick) => pick.type.kind === 'Peer'));
  protected readonly managerPicks = computed(() => this.picks().filter((pick) => pick.type.kind === 'Manager'));
  protected readonly type = computed<RecognitionTypeItem | null>(() => this.picks().find((pick) => pick.type.id === this.typeId())?.type ?? null);
  protected readonly tierName = computed(() => (this.type() ? TIER_LABEL[this.type()!.look.tier] : ''));
  protected readonly firstName = computed(() => this.options()?.recipient?.name.split(' ')[0] ?? 'them');
  protected readonly recipientRole = computed(() => {
    const person = this.options()?.recipient;
    return person ? [person.title, person.department].filter(Boolean).join(' · ') : '';
  });
  protected readonly canNext = computed(() => {
    if (this.stepNo() === 1) return !!this.options()?.recipient && !this.picks().every((pick) => pick.locked);
    const pick = this.picks().find((candidate) => candidate.type.id === this.typeId());
    return !!pick && !pick.locked;
  });
  protected readonly previewArt = computed(() => {
    const type = this.type();
    const person = this.options()?.recipient;
    if (!type || !person) return null;
    const today = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).format(new Date());
    return coinHtml(type.look.tier, type.look.emblem, { name: person.name, label: type.name, date: today, company: this.company() });
  });
  protected readonly sentArt = computed(() => {
    const done = this.sent();
    return done?.look ? medalSvg({ tier: done.look.tier, emblem: done.look.emblem }) : '';
  });

  constructor() {
    const to = inject(ActivatedRoute).snapshot.queryParamMap.get('to');
    void this.pick(to);
  }

  protected async pick(employeeId: string | null): Promise<void> {
    this.recipientId.set(employeeId);
    this.error.set(null);
    try {
      const options = await this.api.giveOptions(employeeId);
      this.options.set(options);
      const chosen = options.types.find((entry) => entry.type.id === this.typeId());
      if (!chosen || chosen.locked) {
        this.typeId.set(null);
      }
    } catch (error) {
      this.error.set(errorText(error, 'The medals could not be loaded.'));
    }
  }

  protected usePrompt(prompt: string): void {
    this.message.set((this.message().trim() ? this.message().trim() + ' ' : '') + prompt + ' ');
    this.messageBox()?.nativeElement.focus();
  }

  protected async send(): Promise<void> {
    const person = this.options()?.recipient;
    const type = this.type();
    if (!person || !type) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      this.sent.set(await this.api.give({ recipientEmployeeId: person.id, typeId: type.id, message: this.message().trim(), isPublic: this.isPublic() }));
      setTimeout(() => burstFrom(this.sentMedal()?.nativeElement, 140, 1.1), 500);
    } catch (error) {
      this.error.set(errorText(error, 'The star could not be sent.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected reset(): void {
    this.sent.set(null);
    this.stepNo.set(1);
    this.typeId.set(null);
    this.message.set('');
    this.isPublic.set(true);
    this.flipped.set(false);
    void this.pick(null);
  }
}

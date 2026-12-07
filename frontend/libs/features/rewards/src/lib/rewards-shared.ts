import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, ViewEncapsulation, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { ApiError } from '@gggs/core/http';
import { OrganisationStore } from '@gggs/core/tenant';
import { RewardsApi } from '@gggs/shared/experience';
import type { AwardPeriod, MedalEmblem, MedalTier, RecognitionItem, TrophyMetal, TrophyStyle } from '@gggs/shared/models';
import { DEFAULT_LOOK, RewardArt, artFor, coinHtml } from './art/reward-art';
import { burst, burstFrom } from './art/confetti';

export const TIER_LABEL: Record<MedalTier, string> = { Platinum: 'Platinum', Gold: 'Gold', Silver: 'Silver', Bronze: 'Bronze' };
export const EMBLEM_LABEL: Record<MedalEmblem, string> = { Star: 'Above & beyond', Bolt: 'Initiative', Heart: 'Team spirit' };
export const TROPHY_LABEL: Record<TrophyStyle, string> = { Cup: 'Cup', Star: 'Star', Crystal: 'Crystal', Laurel: 'Laurel' };
export const METAL_LABEL: Record<TrophyMetal, string> = { Gold: 'Gold', Silver: 'Silver', Platinum: 'Platinum', Rose: 'Rose gold', BlueGlass: 'Blue crystal', RoseGlass: 'Rose crystal' };
export const PERIOD_LABEL: Record<AwardPeriod, string> = { Anytime: 'Any time', Quarterly: 'Quarterly', Annual: 'Annual Day' };

export const errorText = (error: unknown, fallback: string) => (error instanceof ApiError ? error.message : fallback);

/** `sr-tier-gold` and so on: the card colours of a medal's tier. */
export const tierClass = (item: { readonly look?: { readonly tier: MedalTier } }) => 'sr-tier-' + (item.look?.tier ?? 'Silver').toLowerCase();

/** "Tech Lead · Engineering". */
export const roleOf = (item: Pick<RecognitionItem, 'recipientTitle' | 'recipientDepartment'>) => [item.recipientTitle, item.recipientDepartment].filter(Boolean).join(' · ');

/** What a recognition is called: "Gold · Customer hero", or an award's name. */
export const titleOf = (item: RecognitionItem) => (item.kind === 'Award' ? (item.typeName ?? 'Award') : `${TIER_LABEL[item.look?.tier ?? 'Silver']} · ${item.typeName ?? item.ruleName ?? 'Recognition'}`);

function localToday(): Date {
  const now = new Date();
  return new Date(now.getFullYear(), now.getMonth(), now.getDate());
}

/** "Today", "3 days ago", "2 weeks ago", then the date. */
export function relative(iso: string): string {
  const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
  const days = Math.round((localToday().getTime() - new Date(year, month - 1, day).getTime()) / 864e5);
  if (days <= 0) return 'Today';
  if (days === 1) return 'Yesterday';
  if (days < 7) return `${days} days ago`;
  if (days < 14) return '1 week ago';
  if (days < 35) return `${Math.floor(days / 7)} weeks ago`;
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).format(new Date(year, month - 1, day));
}

export const isToday = (iso: string) => relative(iso) === 'Today';

const AVATAR_COLOURS = [['#f0624f', '#b8141c'], ['#3d9c84', '#1f7a64'], ['#8a74e0', '#5539b8'], ['#e08f2c', '#a85c0c'], ['#5a95e6', '#2a5fb8'], ['#e0679c', '#a3285f'], ['#6aa84a', '#3f7e25']];

/** Initials on a colour picked from the name: the same person always gets the same colour. */
@Component({
  selector: 'gggs-sr-avatar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="sr-av" aria-hidden="true" [style.--a]="colours()[0]" [style.--b]="colours()[1]" [style.width.px]="size()" [style.height.px]="size()" [style.font-size.px]="size() * 0.32">{{ initials() }}</span>`,
})
export class RewardAvatar {
  readonly name = input('');
  readonly size = input(38);

  protected readonly initials = computed(() => this.name().split(' ').filter(Boolean).map((part) => part[0]).join('').slice(0, 2).toUpperCase());
  protected readonly colours = computed(() => AVATAR_COLOURS[[...this.name()].reduce((sum, c) => sum + c.charCodeAt(0), 0) % AVATAR_COLOURS.length]);
}

/** A cheer: one per person per recognition, with a little burst. */
@Component({
  selector: 'gggs-sr-cheer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    <button type="button" class="sr-cheer" [class.sr-cheer--on]="cheered()" [attr.aria-pressed]="cheered()" [attr.aria-label]="'Cheer for ' + (item().recipientName ?? 'them') + ', ' + count() + ' cheers'" (click)="cheer($event)">
      <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 11 4.5 8.5a1.5 1.5 0 0 1 2-2L11 11M9 9 6.5 6.5a1.5 1.5 0 0 1 2-2L13 9M11 7l-1-1a1.5 1.5 0 0 1 2-2l6 6c2.5 2.5 2.5 6.5 0 9s-6 2.5-8.5 0L5 14.5a1.5 1.5 0 0 1 2-2L9 14.5" /></svg>
      <b>{{ count() }}</b>
    </button>
  `,
})
export class CheerButton {
  private readonly api = inject(RewardsApi);
  readonly item = input.required<RecognitionItem>();

  private readonly changed = signal<{ readonly count: number } | null>(null);
  protected readonly cheered = computed(() => this.item().cheeredByMe || this.changed() !== null);
  protected readonly count = computed(() => this.changed()?.count ?? this.item().cheers);

  protected async cheer(event: MouseEvent): Promise<void> {
    event.stopPropagation();
    if (this.cheered()) {
      return;
    }

    burstFrom(event.currentTarget as Element, 36, 0.55);
    this.changed.set({ count: this.item().cheers + 1 });
    try {
      this.changed.set({ count: (await this.api.cheer(this.item().id)).cheers });
    } catch {
      this.changed.set(null);
    }
  }
}

/** The back of a medal: who it was awarded to, for what, when, and by which company. */
function engravedBack(item: RecognitionItem, company: string) {
  return { name: item.recipientName ?? '', label: item.typeName ?? 'Star medal', date: new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).format(new Date(item.givenOn)), company };
}

/**
 * A medal or trophy up close. A medal is a coin: drag it round to read the engraved back. A trophy
 * turns to follow the pointer. Escape or the backdrop closes it.
 */
@Component({
  selector: 'gggs-sr-inspect',
  imports: [DatePipe, RewardArt, RewardAvatar, CheerButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { '(document:keydown.escape)': 'closed.emit()' },
  template: `
    @if (item(); as it) {
      <div class="sr sr-overlay">
        <button type="button" class="sr-backdrop" tabindex="-1" aria-label="Close" (click)="closed.emit()"></button>
        <div class="sr-inspect" role="dialog" aria-modal="true" [attr.aria-label]="it.typeName + ' for ' + it.recipientName">
          <button #closeButton type="button" class="sr-close" aria-label="Close" (click)="closed.emit()"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6 6l12 12M18 6 6 18" /></svg></button>
          <div class="sr-inspect__stage {{ stageClass() }}" (pointerdown)="down($event)" (pointermove)="move($event)" (pointerup)="up()" (pointerleave)="leave()">
            <div class="sr-spot"></div>
            <div class="sr-spin" [class.sr-spin--trophy]="isAward()" [class.sr-spin--drag]="dragging()" [style.transform]="transform()" [gggsRewardArt]="art()"></div>
            <span class="sr-drag-hint">{{ isAward() ? 'Move the pointer to see it from every angle' : 'Drag to flip: the back is engraved' }}</span>
          </div>
          <div class="sr-inspect__info">
            <span class="sr-eyebrow"><i></i>{{ isAward() ? it.typeName + ' · ' + it.givenOn.slice(0, 4) : tier() + ' Star · ' + it.typeName }}</span>
            <h2>{{ it.recipientName }}</h2>
            <span class="sr-role">{{ role() }}</span>
            <blockquote>“{{ it.message }}”</blockquote>
            <div class="sr-meta">
              <div><small>{{ isAward() ? 'Presented by' : 'Recognised by' }}</small><b>{{ it.giverName ?? 'The company' }}</b></div>
              <div><small>{{ isAward() ? 'Award' : 'Emblem' }}</small><b>{{ isAward() ? it.typeName : emblem() }}</b></div>
              <div><small>Date</small><b>{{ it.givenOn | date: 'd MMM y' }}</b></div>
              <div><small>Reward</small><b>{{ it.points }} points</b></div>
            </div>
            <div class="sr-inspect__foot">
              <gggs-sr-avatar [name]="it.recipientName ?? ''" [size]="40" />
              <gggs-sr-cheer [item]="it" />
            </div>
          </div>
        </div>
      </div>
    }
  `,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-overlay.css', './styles/sr-cheer.css'],
})
export class InspectDialog {
  private readonly company = inject(OrganisationStore).name;
  readonly item = input<RecognitionItem | null>(null);
  readonly closed = output<void>();

  private readonly closeButton = viewChild<ElementRef<HTMLButtonElement>>('closeButton');
  protected readonly isAward = computed(() => this.item()?.kind === 'Award');
  protected readonly tier = computed(() => TIER_LABEL[this.item()?.look?.tier ?? 'Silver']);
  protected readonly emblem = computed(() => EMBLEM_LABEL[this.item()?.look?.emblem ?? 'Star']);
  protected readonly role = computed(() => (this.item() ? roleOf(this.item()!) : ''));
  protected readonly stageClass = computed(() => (this.isAward() ? 'sr-stage--award' : tierClass(this.item() ?? {})));
  protected readonly art = computed(() => {
    const it = this.item();
    if (!it) return '';
    const look = it.look ?? DEFAULT_LOOK;
    return this.isAward() ? artFor(it) : coinHtml(look.tier, look.emblem, engravedBack(it, this.company()));
  });

  private readonly rotation = signal(0);
  private readonly tilt = signal<{ x: number; y: number } | null>(null);
  protected readonly dragging = signal(false);
  private start: { x: number; r: number } | null = null;
  protected readonly transform = computed(() => {
    const tilt = this.tilt();
    return this.isAward() ? (tilt ? `rotateY(${tilt.x * 30}deg) rotateX(${-tilt.y * 14}deg)` : 'none') : `rotateY(${this.rotation()}deg)`;
  });

  constructor() {
    effect(() => {
      if (this.item()) {
        this.rotation.set(0);
        this.tilt.set(null);
        queueMicrotask(() => this.closeButton()?.nativeElement.focus());
      }
    });
  }

  protected down(event: PointerEvent): void {
    if (this.isAward()) return;
    this.start = { x: event.clientX, r: this.rotation() };
    this.dragging.set(true);
    (event.currentTarget as Element).setPointerCapture?.(event.pointerId);
  }

  protected move(event: PointerEvent): void {
    if (this.isAward()) {
      const box = (event.currentTarget as Element).getBoundingClientRect();
      this.tilt.set({ x: (event.clientX - box.left) / box.width - 0.5, y: (event.clientY - box.top) / box.height - 0.5 });
    } else if (this.start) {
      this.rotation.set(this.start.r + (event.clientX - this.start.x) * 0.7);
    }
  }

  protected up(): void {
    if (this.start) {
      this.start = null;
      this.dragging.set(false);
      this.rotation.set(Math.round(this.rotation() / 180) * 180);
    }
  }

  protected leave(): void {
    if (this.isAward()) this.tilt.set(null);
  }
}

/**
 * Unboxing: a sealed orb, then the medal spins down (or the trophy rises) with confetti and the
 * points counting up. Opening it marks it unboxed, so it happens once.
 */
@Component({
  selector: 'gggs-sr-unbox',
  imports: [RewardArt],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { '(document:keydown.escape)': 'done.emit(null)' },
  template: `
    @if (item(); as it) {
      <div class="sr sr-reveal" [class.sr-reveal--shown]="opened()" role="dialog" aria-modal="true" [attr.aria-label]="'New ' + (isAward() ? 'trophy' : 'medal')">
        <div class="sr-rays"></div>
        <button type="button" class="sr-close" aria-label="Close" (click)="done.emit(null)"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6 6l12 12M18 6 6 18" /></svg></button>
        <div class="sr-reveal__inner">
          @if (!opened()) {
            <button #sealed type="button" class="sr-sealed" (click)="open()">
              <span class="sr-orb"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m12 2 3 6.2 6.8 1-4.9 4.8 1.2 6.8-6.1-3.2-6.1 3.2 1.2-6.8-4.9-4.8 6.8-1Z" /></svg></span>
              <span class="sr-sealed__title">{{ isAward() ? 'You’ve been honoured' : 'Something shiny just arrived' }}</span>
              <span class="sr-sealed__sub">{{ isAward() ? 'There is a trophy with your name on it.' : (it.giverName ?? 'A colleague') + ' recognised your work.' }}</span>
              <span class="sr-tap">Tap to reveal</span>
            </button>
          } @else {
            <span class="sr-rv-t sr-rv-kicker" style="animation-delay: 0.1s">{{ isAward() ? it.typeName + ' · ' + it.givenOn.slice(0, 4) : 'New Star medal unlocked' }}</span>
            <div #stage class="sr-rv-stage" [class.sr-rv-stage--trophy]="isAward()">
              <div class="sr-halo"></div>
              <div [class]="isAward() ? 'sr-rv-trophy' : 'sr-rv-coin'" [class.sr-rv-coin--idle]="idle()" [gggsRewardArt]="art()"></div>
            </div>
            <h2 class="sr-rv-t sr-rv-title" [style.animation-delay]="delay(1, 1.6)">{{ isAward() ? it.typeName : title() }}</h2>
            <span class="sr-rv-t sr-rv-cat" [style.animation-delay]="delay(1.15, 1.75)">{{ subtitle() }}</span>
            <blockquote class="sr-rv-t" [style.animation-delay]="delay(1.3, 1.9)">“{{ it.message }}”<span>{{ it.giverName ?? 'The company' }}</span></blockquote>
            <span class="sr-rv-t sr-rv-points" [style.animation-delay]="delay(1.5, 2.1)"><i class="sr-coin-ico"></i>+{{ shown() }} points added to your wallet</span>
            <div class="sr-rv-t sr-rv-actions" [style.animation-delay]="delay(1.7, 2.3)">
              <button type="button" class="sr-btn sr-btn--gold" (click)="done.emit(isAward() ? 'cabinet' : 'wall')">{{ isAward() ? 'See it in my cabinet' : 'See it on the Wall of Fame' }}</button>
              @if (!isAward()) {
                <button type="button" class="sr-btn sr-btn--ghost" (click)="done.emit('cabinet')">View in my cabinet</button>
              }
            </div>
          }
        </div>
      </div>
    }
  `,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-reveal.css', './styles/sr-overlay.css'],
})
export class UnboxOverlay {
  private readonly api = inject(RewardsApi);
  private readonly company = inject(OrganisationStore).name;
  readonly item = input<RecognitionItem | null>(null);
  /** Where to go next: the wall, the cabinet, or nowhere (closed). */
  readonly done = output<'wall' | 'cabinet' | null>();

  private readonly stage = viewChild<ElementRef<HTMLElement>>('stage');
  private readonly sealed = viewChild<ElementRef<HTMLButtonElement>>('sealed');
  protected readonly opened = signal(false);
  protected readonly idle = signal(false);
  protected readonly shown = signal(0);
  protected readonly isAward = computed(() => this.item()?.kind === 'Award');
  protected readonly title = computed(() => (this.item() ? titleOf(this.item()!) : ''));
  protected readonly subtitle = computed(() => {
    const it = this.item();
    if (!it) return '';
    return this.isAward() ? (it.look?.period === 'Quarterly' ? 'Quarterly award' : 'Annual Day ' + it.givenOn.slice(0, 4)) : EMBLEM_LABEL[it.look?.emblem ?? 'Star'];
  });
  protected readonly art = computed(() => {
    const it = this.item();
    if (!it) return '';
    const look = it.look ?? DEFAULT_LOOK;
    return this.isAward() ? artFor(it) : coinHtml(look.tier, look.emblem, engravedBack(it, this.company()));
  });

  constructor() {
    effect(() => {
      if (this.item()) {
        this.opened.set(false);
        this.idle.set(false);
        this.shown.set(0);
        queueMicrotask(() => this.sealed()?.nativeElement.focus());
      }
    });
  }

  protected delay(award: number, medal: number): string {
    return (this.isAward() ? award : medal) + 's';
  }

  protected open(): void {
    const it = this.item();
    if (!it) return;
    this.opened.set(true);
    this.api.unbox(it.id).catch(() => undefined);
    const award = this.isAward();
    setTimeout(() => burstFrom(this.stage()?.nativeElement, 180, 1.4), award ? 700 : 1300);
    setTimeout(() => {
      burst(innerWidth * 0.2, innerHeight * 0.3, 70);
      burst(innerWidth * 0.8, innerHeight * 0.3, 70);
    }, award ? 1000 : 1600);
    if (!award) setTimeout(() => this.idle.set(true), 1950);
    setTimeout(() => this.countUp(it.points), award ? 1500 : 2200);
  }

  private countUp(to: number): void {
    const started = performance.now();
    const step = (now: number) => {
      const progress = Math.min(1, (now - started) / 1100);
      this.shown.set(Math.round(to * (1 - Math.pow(1 - progress, 3))));
      if (progress < 1) requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
  }
}

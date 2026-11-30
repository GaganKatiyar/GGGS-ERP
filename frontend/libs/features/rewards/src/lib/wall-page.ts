import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { PermissionStore } from '@gggs/core/permissions';
import { RewardsApi } from '@gggs/shared/experience';
import type { CabinetView, MedalTier, RecognitionItem, WallView } from '@gggs/shared/models';
import { RewardArt, artFor, medalSvg, trophySvg } from './art/reward-art';
import { CheerButton, InspectDialog, RewardAvatar, TIER_LABEL, UnboxOverlay, errorText, isToday, relative, roleOf, tierClass } from './rewards-shared';

type WallTab = 'all' | 'awards' | 'medals';

const TIER_CHIPS: readonly { readonly key: MedalTier | 'all'; readonly label: string; readonly c1: string; readonly c2: string }[] = [
  { key: 'all', label: 'All', c1: '#d9cfc8', c2: '#fff' },
  { key: 'Platinum', label: 'Platinum', c1: '#6c83a6', c2: '#fff' },
  { key: 'Gold', label: 'Gold', c1: '#c48d1a', c2: '#fff5cc' },
  { key: 'Silver', label: 'Silver', c1: '#858d99', c2: '#fff' },
  { key: 'Bronze', label: 'Bronze', c1: '#a35b2a', c2: '#ffe1c6' },
];

/**
 * The Wall of Fame: every public medal of the season and each year's awards, as a gallery rather
 * than a leaderboard. New medals waiting for the person arrive sealed and are unboxed from here.
 */
@Component({
  selector: 'gggs-wall-page',
  imports: [DatePipe, RouterLink, RewardArt, RewardAvatar, CheerButton, InspectDialog, UnboxOverlay],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-hero.css', './styles/sr-ticker.css', './styles/sr-wall.css', './styles/sr-cheer.css'],
  template: `
    <div class="sr">
      <section class="sr-hero">
        <div class="sr-hero__copy">
          <span class="sr-eyebrow"><i></i>Wall of Fame · {{ thisYear }}</span>
          <h2>Every win deserves<br /><em>a place on the wall.</em></h2>
          <p class="sr-hero__lead">Not a leaderboard. A gallery of everyone who made a difference: the big launches, the quiet saves and everything in between.</p>
          <div class="sr-acts" style="margin-left: 0">
            @if (canGive) {
              <a class="sr-btn sr-btn--red" routerLink="/me/rewards/give"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20.8 5.7a5.5 5.5 0 0 0-7.8 0L12 6.8l-1.1-1.1a5.5 5.5 0 0 0-7.8 7.8L12 22l8.8-8.5a5.5 5.5 0 0 0 0-7.8Z" /></svg>Recognise someone</a>
            }
            @if (hasEmployee) {
              <a class="sr-btn sr-btn--ghost" routerLink="/me/rewards/cabinet">Visit my cabinet</a>
            }
          </div>
          @if (wall(); as w) {
            <div class="sr-hero__stats">
              <div><b>{{ w.stats.moments }}</b><span>moments celebrated</span></div>
              <div><b>{{ w.stats.people }}</b><span>colleagues on the wall</span></div>
              <div><b>{{ w.stats.honours }}</b><span>award honours</span></div>
            </div>
          }
        </div>
        <div class="sr-stage" aria-hidden="true">
          <div class="sr-beam"></div>
          <div class="sr-float sr-float--a" [gggsRewardArt]="heroArt.left"></div>
          <div class="sr-float sr-float--b" [gggsRewardArt]="heroArt.right"></div>
          <div class="sr-pedestal"></div>
          <div class="sr-hero-trophy" [gggsRewardArt]="heroArt.trophy"></div>
        </div>
      </section>

      @if (ticker().length) {
        <div class="sr-ticker">
          <span class="sr-ticker__label">Just landed</span>
          <div class="sr-ticker__view">
            <div class="sr-ticker__track">
              @for (pass of [0, 1]; track pass) {
                @for (entry of ticker(); track entry.key) {
                  <span class="sr-ticker__item" [attr.aria-hidden]="pass === 1"><span [gggsRewardArt]="entry.art"></span><b>{{ entry.name }}</b> {{ entry.text }}</span>
                }
              }
            </div>
          </div>
        </div>
      }

      @if (you(); as y) {
        <section class="sr-you">
          <span class="sr-you__ring"><gggs-sr-avatar [name]="myName()" [size]="56" /></span>
          <div>
            <h3>{{ firstName() }}, you're on the wall <em>{{ y.count }} {{ y.count === 1 ? 'time' : 'times' }}.</em></h3>
            <p>{{ y.summary }} Every one is a story someone chose to tell about you.</p>
          </div>
          <div class="sr-you__right">
            <div class="sr-you__shelf" [gggsRewardArt]="y.shelf"></div>
            <a class="sr-btn sr-btn--gold sr-btn--sm" routerLink="/me/rewards/cabinet">Open my cabinet</a>
          </div>
        </section>
      }

      <div class="sr-bar-row">
        <div class="sr-seg" role="tablist" aria-label="What to show">
          @for (tab of tabs(); track tab.key) {
            <button type="button" role="tab" [class.sr-seg--on]="view() === tab.key" [attr.aria-selected]="view() === tab.key" (click)="view.set(tab.key)">{{ tab.label }}<span class="sr-n">{{ tab.count }}</span></button>
          }
        </div>
        <label class="sr-search">
          <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="m20 20-4-4" /></svg>
          <input type="search" placeholder="Find a colleague or team" aria-label="Find a colleague or team" [value]="query()" (input)="query.set($any($event.target).value)" />
        </label>
      </div>

      @if (error()) {
        <p class="alert alert--danger" role="alert" style="margin-top: 16px">{{ error() }}</p>
      }

      @if (view() !== 'medals') {
        <div class="sr-sec">
          <div>
            <h2>Awards{{ wall()?.year ? ' · class of ' + wall()!.year : '' }}</h2>
            <p>Presented at Annual Day, plus the Star of the Quarter. Each award has its own trophy.</p>
          </div>
          @if ((wall()?.years?.length ?? 0) > 1) {
            <div class="sr-chips">
              @for (year of wall()!.years; track year) {
                <button type="button" class="sr-chip" [class.sr-chip--on]="wall()!.year === year" [attr.aria-pressed]="wall()!.year === year" (click)="load(year)">{{ year }}</button>
              }
            </div>
          }
        </div>
        @if (awards().length) {
          <div class="sr-plaques">
            @for (card of awards(); track card.item.id) {
              <article class="sr-plaque">
                <button type="button" class="sr-plaque__stage {{ card.metal }}" [attr.aria-label]="'See the ' + card.item.typeName + ' trophy of ' + card.item.recipientName" (click)="inspecting.set(card.item)">
                  <span class="sr-pill sr-pill--year">{{ card.item.givenOn.slice(0, 4) }}</span>
                  @if (card.mine) {
                    <span class="sr-pill sr-pill--me">That's you!</span>
                  }
                  <div class="sr-plaque__trophy" [gggsRewardArt]="card.art"></div>
                </button>
                <div class="sr-plaque__body">
                  <span class="sr-plaque__award">{{ card.item.typeName }}</span>
                  <h3>{{ card.item.recipientName }}</h3>
                  <span class="sr-role">{{ card.role }}</span>
                  <div class="sr-foot"><span>{{ card.item.givenOn | date: 'd MMM y' }}</span><gggs-sr-cheer [item]="card.item" /></div>
                </div>
              </article>
            }
          </div>
        } @else {
          <div class="sr-empty">{{ query() ? 'No one by that name in this year’s awards.' : 'No awards yet. The first Annual Day winners will appear here.' }}</div>
        }
      }

      @if (view() !== 'awards') {
        <div class="sr-sec">
          <div>
            <h2>Star medals · this season</h2>
            <p>The last 90 days, newest first. Every Star is a medal: Platinum, Gold, Silver or Bronze.</p>
          </div>
          <div class="sr-chips">
            @for (chip of tierChips; track chip.key) {
              <button type="button" class="sr-chip" [class.sr-chip--on]="tier() === chip.key" [attr.aria-pressed]="tier() === chip.key" (click)="tier.set(chip.key)"><i class="sr-dot" [style.--c1]="chip.c1" [style.--c2]="chip.c2"></i>{{ chip.label }}</button>
            }
          </div>
        </div>
        @if (medals().length) {
          <div class="sr-mgrid">
            @for (card of medals(); track card.item.id) {
              <article class="sr-mcard {{ card.tier }}" [class.sr-mcard--fresh]="card.item.id === fresh()" [attr.id]="'medal-' + card.item.id">
                <button type="button" class="sr-mcard__stage" [attr.aria-label]="'See the ' + card.title + ' medal of ' + card.item.recipientName" (click)="inspecting.set(card.item)">
                  @if (card.isNew) {
                    <span class="sr-pill sr-pill--new">NEW</span>
                  }
                  <div class="sr-hang" [gggsRewardArt]="card.art"></div>
                </button>
                <div class="sr-mcard__body">
                  <span class="sr-mtier"><i class="sr-dot"></i>{{ card.title }}</span>
                  <div class="sr-who">
                    <gggs-sr-avatar [name]="card.item.recipientName ?? ''" />
                    <div><h3>{{ card.item.recipientName }}</h3><span class="sr-role">{{ card.role }}</span></div>
                  </div>
                  <p class="sr-quote">{{ card.item.message }}</p>
                  <div class="sr-foot"><span>From {{ card.item.giverName ?? 'the company' }} · {{ card.when }}</span><gggs-sr-cheer [item]="card.item" /></div>
                </div>
              </article>
            }
          </div>
        } @else if (wall()) {
          <div class="sr-empty">{{ query() || tier() !== 'all' ? 'No Star medals match that yet.' : 'No medals this season yet. Be the first to recognise someone.' }}</div>
        }
      }

      @if (canGive) {
        <section class="sr-closing">
          <span [gggsRewardArt]="heroArt.star"></span>
          <div><h3>There's room on this wall for everyone.</h3><p>Seen someone go the extra mile? Their next medal could start with you.</p></div>
          <a class="sr-btn sr-btn--red" routerLink="/me/rewards/give">Recognise someone</a>
        </section>
      }

      @if (sealed().length && !unboxing()) {
        <button type="button" class="sr-nudge" (click)="unboxing.set(sealed()[0])">
          <span class="sr-nudge__gift"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m12 2 3 6.2 6.8 1-4.9 4.8 1.2 6.8-6.1-3.2-6.1 3.2 1.2-6.8-4.9-4.8 6.8-1Z" /></svg></span>
          <span><b>{{ sealed().length === 1 ? (sealed()[0].kind === 'Award' ? 'You have a trophy waiting' : 'You have a new medal waiting') : 'You have ' + sealed().length + ' honours waiting' }}</b><span>From {{ sealed()[0].giverName ?? 'the company' }} · tap to unbox</span></span>
        </button>
      }
    </div>

    <gggs-sr-inspect [item]="inspecting()" (closed)="inspecting.set(null)" />
    <gggs-sr-unbox [item]="unboxing()" (done)="unboxed($event)" />
  `,
})
export class WallPage {
  private readonly api = inject(RewardsApi);
  private readonly router = inject(Router);
  private readonly session = inject(SessionStore);

  protected readonly canGive = inject(PermissionStore).has('self.recognition.give');
  protected readonly hasEmployee = !!this.session.user()?.employeeId;
  protected readonly thisYear = new Date().getFullYear();
  protected readonly tierChips = TIER_CHIPS;
  protected readonly heroArt = {
    trophy: trophySvg({ style: 'Cup', metal: 'Gold', plate: 'WALL OF FAME' }),
    left: medalSvg({ tier: 'Platinum', emblem: 'Star' }),
    right: medalSvg({ tier: 'Gold', emblem: 'Heart' }),
    star: trophySvg({ style: 'Star', metal: 'Gold', plate: String(new Date().getFullYear()) }),
  };

  protected readonly wall = signal<WallView | null>(null);
  private readonly cabinet = signal<CabinetView | null>(null);
  protected readonly sealed = signal<readonly RecognitionItem[]>([]);
  protected readonly view = signal<WallTab>('all');
  protected readonly tier = signal<MedalTier | 'all'>('all');
  protected readonly query = signal('');
  protected readonly inspecting = signal<RecognitionItem | null>(null);
  protected readonly unboxing = signal<RecognitionItem | null>(null);
  protected readonly fresh = signal<string | null>(inject(ActivatedRoute).snapshot.queryParamMap.get('fresh'));
  protected readonly error = signal<string | null>(null);

  protected readonly myName = this.session.displayName;
  protected readonly firstName = computed(() => this.myName().split(' ')[0] || 'You');

  private readonly matching = (item: RecognitionItem) => {
    const term = this.query().trim().toLowerCase();
    return !term || [item.recipientName, item.giverName, item.typeName, item.recipientDepartment].some((value) => value?.toLowerCase().includes(term));
  };

  private readonly medalCards = computed(() =>
    (this.wall()?.medals ?? []).map((item) => ({
      item,
      art: artFor(item),
      tier: tierClass(item),
      title: `${TIER_LABEL[item.look?.tier ?? 'Silver']} · ${item.typeName}`,
      role: roleOf(item),
      when: relative(item.givenOn),
      isNew: isToday(item.givenOn),
    })),
  );

  protected readonly medals = computed(() => this.medalCards().filter((card) => (this.tier() === 'all' || card.item.look?.tier === this.tier()) && this.matching(card.item)));

  private readonly awardCards = computed(() => {
    const me = this.session.user()?.employeeId;
    return (this.wall()?.awards ?? []).map((item) => ({ item, art: artFor(item), metal: 'sr-metal-' + (item.look?.metal ?? 'Gold').toLowerCase(), role: roleOf(item), mine: item.recipientEmployeeId === me }));
  });

  protected readonly awards = computed(() => this.awardCards().filter((card) => this.matching(card.item)));

  protected readonly tabs = computed(() => [
    { key: 'all' as const, label: 'All honours', count: this.awards().length + this.medals().length },
    { key: 'awards' as const, label: 'Awards', count: this.awards().length },
    { key: 'medals' as const, label: 'Star medals', count: this.medals().length },
  ]);

  protected readonly ticker = computed(() => [
    ...this.medalCards().slice(0, 7).map((card) => ({ key: card.item.id, art: artFor(card.item, { ribbon: false, mini: true, shine: false }), name: card.item.recipientName ?? '', text: `earned a ${TIER_LABEL[card.item.look?.tier ?? 'Silver']} Star · ${card.when}` })),
    ...this.awardCards().slice(0, 4).map((card) => ({ key: card.item.id, art: card.art, name: card.item.recipientName ?? '', text: `named ${card.item.typeName} ${card.item.givenOn.slice(0, 4)}` })),
  ]);

  protected readonly you = computed(() => {
    const cabinet = this.cabinet();
    if (!cabinet) return null;
    const count = cabinet.medals.length + cabinet.trophies.length;
    if (count === 0) return null;
    const trophies = cabinet.trophies.map((item) => `${item.typeName} ${item.givenOn.slice(0, 4)}`);
    const medals = `${cabinet.medals.length} Star ${cabinet.medals.length === 1 ? 'medal' : 'medals'}`;
    return {
      count,
      summary: (trophies.length ? `${trophies.join(', ')} and ${medals}.` : `${medals}.`),
      shelf: [...cabinet.trophies.slice(0, 2).map((item) => artFor(item)), ...cabinet.medals.slice(0, 5).map((item) => artFor(item, { shine: false }))].join(''),
    };
  });

  constructor() {
    this.load(null);
    if (this.hasEmployee) {
      this.api.cabinet().then((cabinet) => this.cabinet.set(cabinet), () => undefined);
      this.api.sealed().then((items) => this.sealed.set(items), () => undefined);
    }
  }

  protected load(year: number | null): void {
    this.api.wall(year).then(
      (wall) => {
        this.wall.set(wall);
        this.error.set(null);
        const fresh = this.fresh();
        if (fresh) {
          setTimeout(() => document.getElementById('medal-' + fresh)?.scrollIntoView({ behavior: 'smooth', block: 'center' }), 200);
        }
      },
      (error: unknown) => this.error.set(errorText(error, 'The Wall of Fame could not be loaded.')),
    );
  }

  protected unboxed(destination: 'wall' | 'cabinet' | null): void {
    const opened = this.unboxing();
    this.unboxing.set(null);
    if (!opened) return;
    this.sealed.update((items) => items.filter((item) => item.id !== opened.id));
    if (destination === 'cabinet') {
      void this.router.navigate(['/me/rewards/cabinet'], { queryParams: { highlight: opened.id } });
    } else if (destination === 'wall') {
      this.view.set('all');
      this.tier.set('all');
      this.query.set('');
      this.fresh.set(opened.id);
      this.load(opened.kind === 'Award' ? Number(opened.givenOn.slice(0, 4)) : (this.wall()?.year ?? null));
      this.api.cabinet().then((cabinet) => this.cabinet.set(cabinet), () => undefined);
    }
  }
}

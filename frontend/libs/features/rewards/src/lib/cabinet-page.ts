import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { RewardsApi } from '@gggs/shared/experience';
import type { CabinetView, RecognitionItem } from '@gggs/shared/models';
import { RewardArt, artFor, medalSvg } from './art/reward-art';
import { burstFrom } from './art/confetti';
import { EMBLEM_LABEL, InspectDialog, RewardAvatar, TIER_LABEL, UnboxOverlay, errorText, relative, tierClass } from './rewards-shared';

/**
 * One's own trophy cabinet: trophies on the top shelf, medals hanging from the rail, the collection
 * of every medal the company gives (found or not yet), and the journey, newest first.
 */
@Component({
  selector: 'gggs-cabinet-page',
  imports: [DatePipe, RouterLink, RewardArt, RewardAvatar, InspectDialog, UnboxOverlay],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-cabinet.css', './styles/sr-collect.css', './styles/sr-cheer.css'],
  template: `
    <div class="sr">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (cabinet(); as c) {
        <section class="sr-profile">
          <span class="sr-ring"><gggs-sr-avatar [name]="name()" [size]="100" /></span>
          <div>
            <span class="sr-eyebrow"><i></i>{{ c.since ? 'On the Wall of Fame since ' + (c.since | date: 'MMM y') : 'Your first medal is still to come' }}</span>
            <h2>{{ firstName() }}'s <em>trophy cabinet</em></h2>
            <span class="sr-role">A shelf full of stories, not a scoreboard.</span>
          </div>
          <div class="sr-pstats">
            <div class="sr-pstat"><b>{{ c.trophies.length }}</b><span>{{ c.trophies.length === 1 ? 'Award' : 'Awards' }}</span></div>
            <div class="sr-pstat"><b>{{ c.medals.length }}</b><span>Star medals</span></div>
            <div class="sr-pstat"><b>{{ c.cheers }}</b><span>Cheers received</span></div>
            <div class="sr-pstat"><b>{{ c.pointsEarned }}</b><span>Points earned</span></div>
          </div>
        </section>

        <section class="sr-cabinet" aria-label="Cabinet">
          <div class="sr-cabinet__inner">
            <div class="sr-cab-head"><span>Awards</span><i></i></div>
            <div class="sr-shelf-row">
              @for (shelf of trophies(); track shelf.item.id) {
                <button type="button" class="sr-cab-item" [class.sr-cab-item--glow]="shelf.item.id === highlight()" [attr.id]="'cab-' + shelf.item.id" [attr.aria-label]="shelf.item.typeName + ' ' + shelf.item.givenOn.slice(0, 4)" (click)="inspecting.set(shelf.item)">
                  <span [gggsRewardArt]="shelf.art"></span>
                </button>
              }
              <div class="sr-cab-item" style="cursor: default"><div class="sr-slot" style="height: 180px; width: 116px; border-radius: 24px"><div><b>✦</b>Your next award goes here</div></div></div>
            </div>
            <div class="sr-shelf"></div>
            <div class="sr-cab-head"><span>Star medals</span><i></i></div>
            <div class="sr-rail"></div>
            <div class="sr-shelf-row sr-shelf-row--medals">
              @for (shelf of medals(); track shelf.item.id; let index = $index) {
                <button type="button" class="sr-cab-item sr-cab-item--hang" [class.sr-cab-item--glow]="shelf.item.id === highlight()" [attr.id]="'cab-' + shelf.item.id" [style.animation-delay.s]="-index * 1.3" [attr.aria-label]="shelf.label" (click)="inspecting.set(shelf.item)">
                  <span [gggsRewardArt]="shelf.art"></span>
                  <span class="sr-plate">{{ shelf.item.givenOn | date: 'MMM y' }}</span>
                </button>
              }
              <div class="sr-cab-item" style="cursor: default"><div class="sr-slot"><div><b>✦</b>Your next medal goes here</div></div></div>
            </div>
            <div class="sr-shelf"></div>
          </div>
        </section>

        <div class="sr-split">
          <section class="sr-card sr-panel">
            <div class="sr-panel-head">
              <div><h3>Medal collection</h3><p>Every medal the company gives. It's your collection, nobody else's.</p></div>
              <div class="sr-progress"><b>{{ found() }}</b> of {{ c.collection.length }} found<div class="sr-bar"><i [style.width.%]="c.collection.length ? (found() / c.collection.length) * 100 : 0"></i></div></div>
            </div>
            <div class="sr-collection">
              @for (cell of collection(); track cell.entry.type.id) {
                @if (cell.entry.count && cell.first) {
                  <button type="button" class="sr-cell {{ cell.tier }}" (click)="inspecting.set(cell.first)">
                    @if (cell.entry.count > 1) {
                      <span class="sr-count">×{{ cell.entry.count }}</span>
                    }
                    <span [gggsRewardArt]="cell.art"></span>
                    <b>{{ cell.entry.type.name }}</b>
                    <small>{{ cell.tierName }} · found</small>
                  </button>
                } @else {
                  <div class="sr-cell sr-cell--locked" [title]="cell.how">
                    <span [gggsRewardArt]="cell.art"></span>
                    <b>{{ cell.entry.type.name }}</b>
                    <small>{{ cell.how }}</small>
                  </div>
                }
              }
            </div>
          </section>
          <section class="sr-card sr-panel">
            <div class="sr-panel-head"><div><h3>Your journey</h3><p>Every moment, newest first.</p></div></div>
            @if (journey().length) {
              <div class="sr-journey">
                @for (step of journey(); track step.item.id) {
                  <button type="button" class="sr-jrow" (click)="inspecting.set(step.item)">
                    <span class="sr-jic" [gggsRewardArt]="step.art"></span>
                    <span><b>{{ step.title }}</b><span>{{ step.sub }}</span></span>
                  </button>
                }
              </div>
            } @else {
              <div class="sr-empty">Your medals will line up here. <a class="sr-link" routerLink="/me/rewards">See the Wall of Fame</a></div>
            }
          </section>
        </div>
      }
    </div>

    <gggs-sr-inspect [item]="inspecting()" (closed)="inspecting.set(null)" />
    <gggs-sr-unbox [item]="unboxing()" (done)="unboxed($event)" />
  `,
})
export class CabinetPage {
  private readonly api = inject(RewardsApi);
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);

  protected readonly name = this.session.displayName;
  protected readonly firstName = computed(() => this.name().split(' ')[0] || 'Your');
  protected readonly cabinet = signal<CabinetView | null>(null);
  protected readonly highlight = signal<string | null>(inject(ActivatedRoute).snapshot.queryParamMap.get('highlight'));
  protected readonly inspecting = signal<RecognitionItem | null>(null);
  protected readonly unboxing = signal<RecognitionItem | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly trophies = computed(() => (this.cabinet()?.trophies ?? []).map((item) => ({ item, art: artFor(item) })));
  protected readonly medals = computed(() =>
    (this.cabinet()?.medals ?? []).map((item) => ({ item, art: artFor(item), label: `${TIER_LABEL[item.look?.tier ?? 'Silver']} · ${item.typeName}` })),
  );
  protected readonly found = computed(() => (this.cabinet()?.collection ?? []).filter((entry) => entry.count > 0).length);
  protected readonly collection = computed(() => {
    const cabinet = this.cabinet();
    return (cabinet?.collection ?? []).map((entry) => ({
      entry,
      first: cabinet?.medals.find((item) => item.id === entry.firstId) ?? null,
      art: medalSvg({ tier: entry.type.look.tier, emblem: entry.type.look.emblem, ribbon: false, mini: true, shine: entry.count > 0 }),
      tier: tierClass(entry.type),
      tierName: TIER_LABEL[entry.type.look.tier],
      how: `${entry.type.description ?? EMBLEM_LABEL[entry.type.look.emblem]} ${entry.type.kind === 'Peer' ? 'From any colleague' : 'From your manager'} · ${entry.type.points} points`,
    }));
  });
  protected readonly journey = computed(() => {
    const cabinet = this.cabinet();
    if (!cabinet) return [];
    return [...cabinet.medals, ...cabinet.trophies]
      .sort((a, b) => b.givenOn.localeCompare(a.givenOn))
      .map((item) => ({
        item,
        art: artFor(item, { ribbon: false, mini: true, shine: false }),
        title: item.kind === 'Award' ? `${item.typeName} ${item.givenOn.slice(0, 4)}` : `${TIER_LABEL[item.look?.tier ?? 'Silver']} · ${item.typeName}`,
        sub: item.kind === 'Award' ? (item.look?.period === 'Quarterly' ? 'Quarterly award' : 'Annual Day') : `From ${item.giverName ?? 'the company'} · ${relative(item.givenOn)}`,
      }));
  });

  constructor() {
    this.load();
    this.api.sealed().then((items) => this.unboxing.set(items[0] ?? null), () => undefined);
  }

  protected unboxed(destination: 'wall' | 'cabinet' | null): void {
    const opened = this.unboxing();
    this.unboxing.set(null);
    if (opened && destination === 'wall') {
      void this.router.navigate(['/me/rewards'], { queryParams: { fresh: opened.id } });
    } else if (opened) {
      this.highlight.set(opened.id);
      this.load();
    }
  }

  private load(): void {
    this.api.cabinet().then(
      (cabinet) => {
        this.cabinet.set(cabinet);
        const highlight = this.highlight();
        if (highlight) {
          setTimeout(() => {
            const element = document.getElementById('cab-' + highlight);
            element?.scrollIntoView({ behavior: 'smooth', block: 'center' });
            setTimeout(() => burstFrom(element, 110), 600);
          }, 200);
        }
      },
      (error: unknown) => this.error.set(errorText(error, 'Your cabinet could not be loaded.')),
    );
  }
}

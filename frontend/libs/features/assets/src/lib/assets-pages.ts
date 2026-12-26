import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { AssetsApi } from '@gggs/shared/experience';
import type { AssetCategoryItem, AssetItem, AssetRequestItem } from '@gggs/shared/models';
import { EmptyState, FormDialog, PageHeader, StatusBadge } from '@gggs/shared/ui';
import { MODULE_SHORT, message } from './inv-shared';

/** What I hold, confirming I received it, and asking for equipment. */
@Component({
  selector: 'gggs-my-assets-page',
  imports: [DatePipe, PageHeader, StatusBadge, EmptyState, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-page-header title="My assets" subtitle="Equipment and items assigned to you. Return them to IT or Admin when you leave.">
      <button type="button" class="btn btn--primary" (click)="open()">Request equipment</button>
    </gggs-page-header>
    @if (unconfirmed().length) {
      <p class="alert alert--info" role="status"><i class="pi pi-info-circle" aria-hidden="true"></i><span>Please confirm you received {{ unconfirmed().length === 1 ? 'the item' : 'these ' + unconfirmed().length + ' items' }} below.</span></p>
    }
    <section class="panel stack">
      @for (asset of assets(); track asset.id) {
        <div class="xp__row">
          <span><strong>{{ asset.name }}</strong> <span class="muted">{{ asset.tag }}</span></span>
          <span>{{ asset.categoryName }} · {{ moduleLabel[asset.module ?? 'It'] }}{{ asset.serialNumber ? ' · ' + asset.serialNumber : '' }}</span>
          <span class="muted">since {{ asset.assignedOn | date: 'd MMM y' }}{{ asset.accessories ? ' · with ' + asset.accessories : '' }}{{ asset.expectedReturnOn ? ' · due back ' + (asset.expectedReturnOn | date: 'd MMM y') : '' }}</span>
          <span>
            @if (asset.acknowledgedOn) {
              <span class="muted">Received {{ asset.acknowledgedOn | date: 'd MMM' }}</span>
            } @else {
              <button type="button" class="btn btn--sm btn--primary" [disabled]="busy()" (click)="acknowledge(asset.id)">Confirm receipt</button>
            }
          </span>
          <gggs-status-badge [status]="asset.status" />
        </div>
      } @empty {
        <gggs-empty-state icon="pi pi-desktop" title="Nothing assigned to you" />
      }
    </section>
    <section class="panel stack">
      <h2 class="xp__heading">My requests</h2>
      @for (request of requests(); track request.id) {
        <div class="xp__row">
          <span><strong>{{ request.categoryName }}</strong></span>
          <span>{{ request.reason }}</span>
          <span class="muted">{{ request.createdDate | date: 'd MMM y' }}{{ request.response ? ' · ' + request.response : '' }}</span>
          <span>
            @if (request.status === 'Requested') {
              <button type="button" class="btn btn--link btn--sm" (click)="cancel(request.id)">Cancel</button>
            }
          </span>
          <gggs-status-badge [status]="request.status" />
        </div>
      } @empty {
        <p class="muted">No requests.</p>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>

    <gggs-form-dialog [(visible)]="dialogOpen" title="Request equipment" saveLabel="Request" [busy]="busy()" [error]="formError()" [saveDisabled]="!categoryId() || !reason().trim()" (save)="request()">
      <div class="stack">
        <label class="field">
          <span class="field__label">What you need</span>
          <select [value]="categoryId()" (change)="categoryId.set($any($event.target).value)">
            <option value="">Select</option>
            @for (category of categories(); track category.id) {
              <option [value]="category.id" [selected]="category.id === categoryId()">{{ category.name }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Why</span>
          <textarea rows="3" maxlength="500" [value]="reason()" (input)="reason.set($any($event.target).value)"></textarea>
        </label>
      </div>
    </gggs-form-dialog>
  `,
})
export class MyAssetsPage {
  private readonly api = inject(AssetsApi);

  protected readonly moduleLabel = MODULE_SHORT;
  protected readonly assets = signal<readonly AssetItem[]>([]);
  protected readonly requests = signal<readonly AssetRequestItem[]>([]);
  protected readonly categories = signal<readonly AssetCategoryItem[]>([]);
  protected readonly dialogOpen = signal(false);
  protected readonly categoryId = signal('');
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly unconfirmed = computed(() => this.assets().filter((asset) => !asset.acknowledgedOn));

  constructor() {
    this.api.mine().then((assets) => this.assets.set(assets), (error: unknown) => this.error.set(message(error, 'Your assets could not be loaded.')));
    this.api.myRequests().then((requests) => this.requests.set(requests), () => undefined);
    this.api.categories().then((categories) => this.categories.set(categories.filter((category) => category.isActive && (category.tracking ?? 'Tracked') === 'Tracked')), () => undefined);
  }

  protected open(): void {
    this.categoryId.set('');
    this.reason.set('');
    this.formError.set(null);
    this.dialogOpen.set(true);
  }

  protected async acknowledge(id: string): Promise<void> {
    this.busy.set(true);
    try {
      this.assets.set(await this.api.acknowledge(id));
    } catch (error) {
      this.error.set(message(error, 'That could not be confirmed.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async request(): Promise<void> {
    this.busy.set(true);
    try {
      this.requests.set(await this.api.request(this.categoryId(), this.reason()));
      this.dialogOpen.set(false);
    } catch (error) {
      this.formError.set(message(error, 'The request could not be sent.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async cancel(id: string): Promise<void> {
    try {
      this.requests.set(await this.api.cancelRequest(id));
    } catch (error) {
      this.error.set(message(error, 'The request could not be cancelled.'));
    }
  }
}

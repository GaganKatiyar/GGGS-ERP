import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ConfirmationService } from 'primeng/api';
import { SessionStore } from '@gggs/core/auth';
import { ApiError } from '@gggs/core/http';
import { PermissionStore } from '@gggs/core/permissions';
import { DataTable, DataTableCell, type DataTableColumn, type DataTableQuery } from '@gggs/shared/data-table';
import { PageHeader } from '@gggs/shared/ui';
import type { PagedResult, UserListItem, UserStatus } from '@gggs/shared/models';
import { AdminApi } from '@gggs/shared/identity';

/** A user as a table row; the last column holds the buttons. */
type UserRow = UserListItem & { readonly actions: string };

/** Everyone who can sign in. */
@Component({
  selector: 'gggs-user-list-page',
  imports: [RouterLink, PageHeader, DataTable, DataTableCell],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-page-header title="Users" subtitle="Everyone who can sign in." />

    @if (actionError()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ actionError() }}</span></p>
    }

    <gggs-data-table
      [result]="rows()"
      [columns]="columns"
      [loading]="isLoading()"
      exportName="users"
      emptyTitle="No users yet"
      emptyDescription="Invite the first one to see them here."
      (queryChange)="load($event)"
    >
      <label tableToolbar class="filter">
        <span class="filter__label">Status</span>
        <select [value]="statusFilter()" (change)="onStatusChange($event)">
          <option value="">All</option>
          <option value="Invited">Invited</option>
          <option value="Active">Active</option>
          <option value="Locked">Locked</option>
          <option value="Disabled">Disabled</option>
        </select>
      </label>

      <span tableAction>
        @if (canInvite) {
          <a class="btn btn--primary btn--sm" routerLink="/admin/users/invite"><i class="pi pi-plus" aria-hidden="true"></i> Invite user</a>
        }
      </span>

      <ng-template gggsCell="actions" let-user>
        <div class="row-actions">
          <a class="btn btn--sm" [routerLink]="['/admin/users', user.id, 'access']" [attr.aria-label]="'View access of ' + user.displayName">Access</a>
          @if (canManage) {
            <a class="btn btn--sm" [routerLink]="['/admin/users', user.id, 'roles']" [attr.aria-label]="'Manage roles of ' + user.displayName">Roles</a>
          }
          @if (canLock) {
            @switch (user.status) {
              @case ('Locked') {
                <button type="button" class="btn btn--sm" [disabled]="isActing()" (click)="unlock(user)" [attr.aria-label]="'Unlock ' + user.displayName">Unlock</button>
              }
              @case ('Disabled') {
                <button type="button" class="btn btn--sm" [disabled]="isActing()" (click)="enable(user)" [attr.aria-label]="'Enable ' + user.displayName">Enable</button>
              }
              @default {
                <button type="button" class="btn btn--sm" [disabled]="isActing() || isMe(user)" [title]="isMe(user) ? 'You cannot disable your own account' : ''" (click)="disable(user)" [attr.aria-label]="'Disable ' + user.displayName">Disable</button>
              }
            }
          }
          @if (canManage) {
            <button type="button" class="btn btn--sm btn--danger" [disabled]="isActing() || isMe(user)" [title]="isMe(user) ? 'You cannot delete your own account' : ''" (click)="confirmDelete(user)" [attr.aria-label]="'Delete ' + user.displayName">Delete</button>
          }
        </div>
      </ng-template>
    </gggs-data-table>
  `,
  styles: `
    .filter {
      display: flex;
      align-items: center;
      gap: var(--gggs-space-2, 0.5rem);
      font-size: var(--gggs-font-size-base, 0.875rem);
    }

    .filter__label {
      font-weight: var(--gggs-font-weight-semibold, 600);
    }

    .row-actions {
      display: flex;
      justify-content: flex-end;
      gap: 0.35rem;
      white-space: nowrap;
    }
  `,
})
export class UserListPage {
  private readonly api = inject(AdminApi);
  private readonly confirmation = inject(ConfirmationService);
  private readonly session = inject(SessionStore);
  private readonly permissions = inject(PermissionStore);
  private lastQuery: DataTableQuery = { page: 1, pageSize: 100 };

  protected readonly canInvite = this.permissions.has('admin.user.invite');
  protected readonly canManage = this.permissions.has('admin.user.manage');
  protected readonly canLock = this.permissions.has('admin.user.lock');

  protected readonly isLoading = signal(false);
  protected readonly isActing = signal(false);
  protected readonly actionError = signal<string | null>(null);
  protected readonly result = signal<PagedResult<UserListItem> | null>(null);
  protected readonly statusFilter = signal<UserStatus | ''>('');

  protected readonly rows = computed<PagedResult<UserRow> | null>(() => {
    const result = this.result();
    return result && { ...result, items: result.items.map((user) => ({ ...user, actions: '' })) };
  });

  protected readonly columns: readonly DataTableColumn<UserRow>[] = [
    { field: 'displayName', header: 'Name', sortable: true },
    { field: 'email', header: 'Email' },
    { field: 'status', header: 'Status', width: '6rem' },
    { field: 'userType', header: 'Type', width: '7rem' },
    { field: 'lastLoginDate', header: 'Last sign-in', width: '11rem', format: 'datetime' },
    { field: 'actions', header: 'Actions', align: 'right', width: '19rem' },
  ];

  constructor() {
    void this.load(this.lastQuery);
  }

  /** Nobody can disable or delete the account they are signed in with. */
  protected isMe(user: UserListItem): boolean {
    return user.id === this.session.user()?.userId;
  }

  protected onStatusChange(event: Event): void {
    this.statusFilter.set((event.target as HTMLSelectElement).value as UserStatus | '');
    void this.load({ ...this.lastQuery, page: 1 });
  }

  protected async load(query: DataTableQuery): Promise<void> {
    this.lastQuery = query;
    this.isLoading.set(true);

    try {
      this.result.set(
        await this.api.listUsers({
          page: query.page,
          pageSize: query.pageSize,
          status: this.statusFilter() || undefined,
        }),
      );
    } finally {
      this.isLoading.set(false);
    }
  }

  protected async disable(user: UserListItem): Promise<void> {
    await this.runAction(() => this.api.disableUser(user.id));
  }

  protected async enable(user: UserListItem): Promise<void> {
    await this.runAction(() => this.api.enableUser(user.id));
  }

  protected async unlock(user: UserListItem): Promise<void> {
    await this.runAction(() => this.api.unlockUser(user.id));
  }

  protected confirmDelete(user: UserListItem): void {
    this.confirmation.confirm({
      header: `Delete ${user.displayName}?`,
      message: `${user.displayName} (${user.email}) is signed out, loses every role and can no longer sign in. This cannot be undone, but the same email can be invited again. To only block sign-in for now, disable the account instead.`,
      icon: 'pi pi-exclamation-triangle',
      acceptLabel: 'Delete',
      rejectLabel: 'Keep it',
      acceptButtonProps: { severity: 'danger' },
      rejectButtonProps: { severity: 'secondary', outlined: true },
      defaultFocus: 'reject',
      closeOnEscape: true,
      accept: () => void this.runAction(() => this.api.deleteUser(user.id)),
    });
  }

  private async runAction(action: () => Promise<void>): Promise<void> {
    this.isActing.set(true);
    this.actionError.set(null);

    try {
      await action();
      await this.load(this.lastQuery);
    } catch (error) {
      this.actionError.set(error instanceof ApiError ? error.message : 'That could not be completed. Try again.');
    } finally {
      this.isActing.set(false);
    }
  }
}

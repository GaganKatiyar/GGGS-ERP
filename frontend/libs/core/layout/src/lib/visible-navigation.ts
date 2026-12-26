import { Injectable, computed, inject } from '@angular/core';
import { SessionStore } from '@gggs/core/auth';
import { PermissionStore } from '@gggs/core/permissions';
import type { DataScope } from '@gggs/shared/models';
import { NAVIGATION, filterNavigation, isBuilt, type NavItem } from './navigation';

/** What decides someone's menu: the permissions they hold, the organisation's licence, and whether they are an employee. */
export interface NavigationAccess {
  readonly hasPermission: (code: string) => boolean;
  readonly hasFeature: (feature: string) => boolean;
  readonly hasEmployee: boolean;
  /** How far a held permission reaches. Left out, every permission held counts as organisation-wide. */
  readonly scopeOf?: (code: string) => DataScope | undefined;
}

/** Reaches that stop at someone's own records, their team or their department. */
const TEAM_REACHES: ReadonlySet<DataScope> = new Set<DataScope>(['Own', 'DirectReports', 'AllReports', 'Department']);

/** Whether a permission held at this reach covers a branch or more; an unknown reach counts as wide. */
export function isOrganisationWide(scope: DataScope | undefined): boolean {
  return scope === undefined || !TEAM_REACHES.has(scope);
}

/** Whether one entry is shown to someone with this access - the rule the rail, the launcher and the access screens share. */
export function canSee(item: NavItem, access: NavigationAccess): boolean {
  if (!isBuilt(item)) {
    return false;
  }

  if (item.feature !== undefined && !access.hasFeature(item.feature)) {
    return false;
  }

  if (item.alsoNeedsFeature !== undefined && !access.hasFeature(item.alsoNeedsFeature)) {
    return false;
  }

  if (item.needsEmployee === true && !access.hasEmployee) {
    return false;
  }

  if (item.alsoNeedsPermission !== undefined && !access.hasPermission(item.alsoNeedsPermission)) {
    return false;
  }

  if (item.permissions === undefined) {
    return true;
  }

  const held = item.permissions.filter((code) => access.hasPermission(code));
  if (held.length === 0) {
    return false;
  }

  if (item.reach === undefined) {
    return true;
  }

  // A manager holding HR's permissions for their own people gets the team's pages, not HR's.
  const wide = held.some((code) => isOrganisationWide(access.scopeOf?.(code)));
  return item.reach === 'organisation' ? wide : !wide;
}

/** The menu someone with this access sees. */
export function navigationFor(access: NavigationAccess, items: readonly NavItem[] = NAVIGATION): NavItem[] {
  return filterNavigation(items, (item) => canSee(item, access));
}

/** The first of a page's permissions this access holds - the one that puts the page in the menu. */
export function unlockingPermission(item: NavItem, hasPermission: (code: string) => boolean): string | undefined {
  return item.permissions?.find((code) => hasPermission(code));
}

/**
 * The navigation the signed-in user can actually reach, worked out once for the rail, the launcher
 * and the Settings home, so they can never disagree about what someone may open.
 */
@Injectable({ providedIn: 'root' })
export class VisibleNavigation {
  private readonly permissions = inject(PermissionStore);
  private readonly session = inject(SessionStore);

  readonly items = computed(() =>
    navigationFor({
      hasPermission: (code) => this.permissions.has(code),
      hasFeature: (feature) => this.permissions.hasFeature(feature),
      hasEmployee: !!this.session.user()?.employeeId,
      scopeOf: (code) => this.permissions.scopeFor(code),
    }),
  );
}

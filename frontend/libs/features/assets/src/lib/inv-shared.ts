import { ApiError } from '@gggs/core/http';
import type { AssetItem, AssetStatus, AssignTarget, HolderKind, InventoryModule, InventoryPlaceItem, PlaceKind } from '@gggs/shared/models';

/** Pieces the inventory screens share: labels, who holds an item, and the place tree. */

export const message = (error: unknown, fallback: string): string => (error instanceof ApiError ? error.message : fallback);

export const MODULE_TITLE: Readonly<Record<InventoryModule, string>> = { It: 'IT Equipment Inventory', Admin: 'Admin Inventory' };
export const MODULE_SHORT: Readonly<Record<InventoryModule, string>> = { It: 'IT equipment', Admin: 'Admin' };

export const STATUS_LABEL: Readonly<Record<AssetStatus, string>> = { InStock: 'In stock', Assigned: 'Assigned', InRepair: 'In repair', Retired: 'Retired', Lost: 'Lost' };
export const STATUS_TONE: Readonly<Record<AssetStatus, string>> = { InStock: 'stock', Assigned: 'assigned', InRepair: 'repair', Retired: 'retired', Lost: 'retired' };

export const PLACE_LABEL: Readonly<Record<PlaceKind, string>> = { Office: 'Office', Floor: 'Floor', Room: 'Room', Desk: 'Desk', Store: 'Store' };

export const TARGETS: readonly { readonly value: AssignTarget; readonly label: string; readonly hint: string }[] = [
  { value: 'Employee', label: 'Employee', hint: 'A person keeps it' },
  { value: 'Desk', label: 'Desk', hint: 'Stays at a desk' },
  { value: 'Room', label: 'Room', hint: 'Meeting room, pantry…' },
  { value: 'Client', label: 'Customer', hint: 'At a customer site' },
  { value: 'Department', label: 'Department', hint: 'Issued to a team' },
];

/** The small label beside the holder: Employee, Desk, Room or Customer. */
export function holderLabel(item: AssetItem): string {
  switch (item.holderKind) {
    case 'Employee':
      return 'Employee';
    case 'Place':
      return item.placeKind === 'Desk' ? 'Desk' : 'Room';
    case 'Client':
      return 'Customer';
    default:
      return item.assignedName ? 'Employee' : '';
  }
}

/** Who or what holds it, and a second line with where. */
export function holderText(item: AssetItem): { name: string; sub: string } | null {
  if (item.status !== 'Assigned') {
    return null;
  }

  switch (item.holderKind as HolderKind | undefined) {
    case 'Place':
      return { name: item.placeName ?? 'A place', sub: item.placePath ?? '' };
    case 'Client':
      return { name: item.clientName ?? 'A customer', sub: [item.clientSite, item.expectedReturnOn ? `back by ${shortDate(item.expectedReturnOn)}` : null].filter(Boolean).join(' · ') };
    default:
      return { name: item.assignedName ?? 'An employee', sub: item.acknowledgedOn ? 'Receipt confirmed' : 'Not confirmed yet' };
  }
}

/** Where the item physically is now. */
export function whereText(item: AssetItem): string {
  if (item.status === 'InRepair') {
    return item.repairVendor ?? 'With the repairer';
  }

  if (item.status === 'Assigned') {
    return item.holderKind === 'Place' ? (item.placePath ?? '') : item.holderKind === 'Client' ? 'Customer site' : (item.locationName ?? '');
  }

  return item.storeName ?? item.locationName ?? 'Not in a store';
}

export const shortDate = (iso: string | null | undefined): string => (iso ? new Date(`${iso.slice(0, 10)}T00:00:00`).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : '');

export const todayIso = (): string => {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
};

/** The places under a parent (direct children only). */
export const childrenOf = (places: readonly InventoryPlaceItem[], parentId: string | null): readonly InventoryPlaceItem[] =>
  places.filter((place) => (place.parentId ?? null) === parentId && place.isActive);

/** Desks or rooms anywhere under a place. */
export function spotsUnder(places: readonly InventoryPlaceItem[], rootId: string, kind: 'Desk' | 'Room'): readonly InventoryPlaceItem[] {
  const under = new Set<string>([rootId]);
  let grew = true;
  while (grew) {
    grew = false;
    for (const place of places) {
      if (place.parentId && under.has(place.parentId) && !under.has(place.id)) {
        under.add(place.id);
        grew = true;
      }
    }
  }

  return places.filter((place) => place.kind === kind && place.isActive && place.parentId && under.has(place.parentId));
}

/** The kinds that can sit under a parent kind (or at the top). */
export function childKinds(parent: PlaceKind | null): readonly PlaceKind[] {
  if (!parent) {
    return ['Office'];
  }

  if (parent === 'Office') {
    return ['Floor', 'Room', 'Desk', 'Store'];
  }

  return parent === 'Floor' ? ['Room', 'Desk', 'Store'] : [];
}

export const money = (value: number | null | undefined): string => (value || value === 0 ? `₹ ${Math.round(value).toLocaleString('en-IN')}` : '—');

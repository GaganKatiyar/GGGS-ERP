import { Injectable, inject, signal } from '@angular/core';
import type { OrgUnit } from '@gggs/shared/models';
import { OrgStructureApi } from '@gggs/shared/org-reference';

/** The business unit projects are delivered from: code DEL, or a unit named "Delivery". */
export function isDeliveryUnit(unit: Pick<OrgUnit, 'code' | 'name'>): boolean {
  return unit.code.toUpperCase() === 'DEL' || /\bdelivery\b/i.test(unit.name);
}

/**
 * Which departments a booking can name: those in the delivery business unit. Until any department is
 * mapped to that unit there is no filter, so the dropdown never ends up empty.
 */
@Injectable({ providedIn: 'root' })
export class DeliveryDepartments {
  private readonly org = inject(OrgStructureApi);

  /** For the department dropdown's `where`; null shows every department. */
  readonly filter = signal<((row: OrgUnit) => boolean) | null>(null);

  constructor() {
    // Read once, the first time a sales screen asks; a failed read leaves every department offered.
    this.read().catch(() => undefined);
  }

  private async read(): Promise<void> {
    const [units, departments] = await Promise.all([this.org.active('business-units'), this.org.active('departments')]);
    const delivery = new Set(units.filter(isDeliveryUnit).map((unit) => unit.id));
    const inDelivery = (row: OrgUnit): boolean => typeof row['businessUnitId'] === 'string' && delivery.has(row['businessUnitId']);
    if (departments.some((row) => !row['parentDepartmentId'] && inDelivery(row))) {
      this.filter.set(inDelivery);
    }
  }
}

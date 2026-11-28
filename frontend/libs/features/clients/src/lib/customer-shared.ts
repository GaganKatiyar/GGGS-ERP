import { ApiError } from '@gggs/core/http';
import { LOOKUP_LISTS } from '@gggs/shared/models';

/** The API's message when there is one, otherwise the fallback. */
export function message(error: unknown, fallback: string): string {
  return error instanceof ApiError ? error.message : fallback;
}

export function initials(name: string | null | undefined): string {
  return (name ?? '')
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0])
    .join('')
    .toUpperCase();
}

/** "2017-08-23" as "23 Aug 2017". */
export function shortDate(iso: string | null | undefined): string {
  if (!iso) {
    return '—';
  }

  const [year, month, day] = iso.split('-').map(Number);
  return new Date(year!, (month ?? 1) - 1, day ?? 1).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

/** The lists behind the customer, project and partner forms, as the Lists screen groups them. */
export const CUSTOMER_LISTS: readonly { readonly group: string; readonly code: string; readonly label: string; readonly parent?: string; readonly usedOn: string }[] = [
  { group: 'Customers', code: LOOKUP_LISTS.customerGeography, label: 'Geography', usedOn: 'Customer › Geography' },
  { group: 'Customers', code: LOOKUP_LISTS.customerDomain, label: 'Domain', usedOn: 'Customer › Domain' },
  { group: 'Customers', code: LOOKUP_LISTS.customerSubDomain, label: 'Sub domain', parent: LOOKUP_LISTS.customerDomain, usedOn: 'Customer › Sub domain (follows Domain)' },
  { group: 'Customers', code: LOOKUP_LISTS.leadSource, label: 'Lead source', usedOn: 'Customer › Lead source' },
  { group: 'Customers', code: LOOKUP_LISTS.leadProcessing, label: 'Lead processing type', usedOn: 'Customer › Lead processing type' },
  { group: 'Customers', code: LOOKUP_LISTS.contactRelationship, label: 'Contact relationship', usedOn: 'Customer contact › Relationship' },
  { group: 'Customers', code: LOOKUP_LISTS.stakeholderRole, label: 'Stakeholder role', usedOn: 'Customer contact › Stakeholder role' },
  { group: 'Projects', code: LOOKUP_LISTS.techStack, label: 'Technology stack', usedOn: 'Project › Technology stack' },
  { group: 'Projects', code: LOOKUP_LISTS.subTechStack, label: 'Sub technology stack', parent: LOOKUP_LISTS.techStack, usedOn: 'Project › Sub technology stack (follows Technology stack)' },
  { group: 'Projects', code: LOOKUP_LISTS.projectOffering, label: 'Offering', usedOn: 'Project › Offering' },
  { group: 'Projects', code: LOOKUP_LISTS.projectServiceType, label: 'Project type', usedOn: 'Project › Project type' },
  { group: 'Projects', code: LOOKUP_LISTS.productAlignment, label: 'Product / service alignment', usedOn: 'Project › Product / service alignment' },
  { group: 'Projects', code: LOOKUP_LISTS.projectCategory, label: 'Project category', usedOn: 'Project › Category' },
  { group: 'Billing', code: LOOKUP_LISTS.currency, label: 'Currencies', usedOn: 'Customer and partner › Currency' },
];

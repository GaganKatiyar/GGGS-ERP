import type { Employee360Section } from '@gggs/shared/models';

/** The Profile tab's sections; each was a tab of its own, so a link to one of those opens Profile. */
export const PROFILE_PARTS = [
  { id: 'organization', label: 'Organization' },
  { id: 'personal', label: 'Personal & contact' },
  { id: 'family', label: 'Family & emergency' },
  { id: 'education', label: 'Education' },
  { id: 'experience', label: 'Experience' },
  { id: 'statutory', label: 'Statutory & bank' },
] as const;

const PROFILE_KEYS = new Set<string>(PROFILE_PARTS.map((part) => part.id));

/** The tab a `tab` query parameter opens: one of the former profile tabs opens Profile. */
export function tabFor(tab: string | undefined): string {
  return !tab ? 'overview' : PROFILE_KEYS.has(tab) ? 'profile' : tab;
}

/** One Profile section in place of the six profile tabs, should the API still list them separately. */
export function foldProfile(sections: readonly Employee360Section[]): Employee360Section[] {
  const folded: Employee360Section[] = [];
  for (const section of sections) {
    if (!PROFILE_KEYS.has(section.key)) {
      folded.push(section);
    } else if (!folded.some((item) => item.key === 'profile')) {
      folded.push({ ...section, key: 'profile', title: 'Profile', available: true });
    }
  }

  return folded;
}

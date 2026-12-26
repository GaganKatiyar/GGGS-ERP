import { describe, expect, it } from 'vitest';
import type { DataScope } from '@gggs/shared/models';
import { locate } from './navigation';
import { isOrganisationWide, navigationFor } from './visible-navigation';

/** The menu of someone holding these permissions at these reaches, with every plan feature on. */
function menuOf(grants: Record<string, DataScope>) {
  return navigationFor({
    hasPermission: (code) => code in grants,
    hasFeature: () => true,
    hasEmployee: true,
    scopeOf: (code) => grants[code],
  });
}

const pagesOf = (menu: ReturnType<typeof menuOf>, label: string) => menu.find((group) => group.label === label)?.children?.map((page) => page.label);

/** A line manager on delivery: HR's permissions, but only for their own people and projects. */
const MANAGER: Record<string, DataScope> = {
  'employee.profile.view': 'Department',
  'leave.request.view': 'Department',
  'attendance.record.view': 'AllReports',
  'onboarding.case.view': 'AllReports',
  'org.structure.view': 'Tenant',
  'skill.skill.view': 'Tenant',
  'career.path.view': 'Tenant',
  'performance.cycle.view': 'Tenant',
  'performance.goal.manage': 'AllReports',
  'performance.review.view': 'AllReports',
  'learning.course.view': 'Tenant',
  'learning.enrollment.view': 'AllReports',
  'spend.claim.view': 'AllReports',
  'separation.case.view': 'AllReports',
  'reward.recognition.view': 'AllReports',
  'client.client.view': 'Tenant',
  'contract.contract.view': 'Tenant',
  'project.project.view': 'Own',
  'project.financials.view': 'Own',
  'document.file.view': 'Own',
  'master-data.lookup.view': 'Tenant',
};

/** HR, holding the same permissions for everyone. */
const HR: Record<string, DataScope> = Object.fromEntries(Object.keys(MANAGER).map((code) => [code, 'Tenant' as DataScope]));

describe('isOrganisationWide', () => {
  it('counts a branch or more as wide, and a department or less as a team', () => {
    expect(['Own', 'DirectReports', 'AllReports', 'Department'].map((scope) => isOrganisationWide(scope as DataScope))).toEqual([false, false, false, false]);
    expect(['Branch', 'Company', 'BusinessUnit', 'Tenant'].map((scope) => isOrganisationWide(scope as DataScope))).toEqual([true, true, true, true]);
    expect(isOrganisationWide(undefined)).toBe(true);
  });
});

describe('a manager’s menu', () => {
  const menu = menuOf(MANAGER);
  const labels = menu.map((group) => group.label);

  it('leaves out HR’s and finance’s modules, whose permissions they hold only for their own people and projects', () => {
    for (const label of ['HR Portal', 'Appraisal Admin', 'Exits', 'Invoicing', 'Customers', 'Inventory', 'Finance & Accounts']) {
      expect(labels, label).not.toContain(label);
    }
    expect(pagesOf(menu, 'Learning & Development')).toBeUndefined();
  });

  it('looks after their people from My Team', () => {
    expect(pagesOf(menu, 'My Team')).toEqual([
      'Team overview',
      'Team attendance',
      'Team leave',
      'Team onboarding',
      'Team goals',
      'Team learning',
      'Team expenses',
      'Team recognitions',
      'Team exits',
    ]);
    expect(locate(menu, '/goals/42')?.group.label).toBe('My Team');
  });

  it('still sees their own projects', () => {
    expect(pagesOf(menu, 'Projects')).toContain('Project Dashboard');
  });
});

describe('HR’s menu', () => {
  const menu = menuOf(HR);

  it('has the organisation pages, and none of the team copies of them', () => {
    expect(pagesOf(menu, 'HR Portal')).toEqual(['Directory', 'Org chart', 'Org structure', 'Onboarding', 'Attendance', 'Leave requests']);
    expect(pagesOf(menu, 'Appraisal Admin')).toEqual(['Review cycles', 'Goals']);
    expect(pagesOf(menu, 'My Team')).toEqual(['Team overview', 'Team attendance', 'Team leave']);
    expect(locate(menu, '/goals/42')?.group.label).toBe('Appraisal Admin');
  });
});

describe('pages that need a second permission', () => {
  const routesOf = (grants: Record<string, DataScope>) => menuOf(grants).flatMap((group) => (group.children ?? []).map((page) => page.route));
  const asked = { 'admin.user.view': 'Tenant', 'master-data.lookup.manage': 'Tenant', 'document.file.view': 'Tenant' } as const;

  it('are left out for HR, who could not open them', () => {
    const routes = routesOf(asked);
    for (const route of ['/admin/access', '/clients/lists', '/projects/documents']) {
      expect(routes, route).not.toContain(route);
    }
    expect(routes).toContain('/admin/users');
  });

  it('are offered to whoever holds both', () => {
    const routes = routesOf({ ...asked, 'admin.role.view': 'Tenant', 'client.client.view': 'Tenant', 'project.project.view': 'Tenant' });
    for (const route of ['/admin/access', '/clients/lists', '/projects/documents']) {
      expect(routes, route).toContain(route);
    }
  });
});

describe('an employee’s menu', () => {
  it('shows no organisation module for the lookups, structure and own files every form needs', () => {
    const menu = menuOf({ 'org.structure.view': 'Tenant', 'master-data.lookup.view': 'Tenant', 'document.file.view': 'Own', 'project.project.view': 'Own' });
    expect(menu.map((group) => group.label)).toEqual(['Dashboard', 'Projects', 'Help & Wiki']);
  });
});

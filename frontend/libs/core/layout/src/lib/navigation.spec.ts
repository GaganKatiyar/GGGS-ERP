import { describe, expect, it } from 'vitest';
import { NAVIGATION, SETTINGS_SECTIONS, entryRoute, filterMenu, filterNavigation, isBuilt, isUnder, locate, moduleTabs, searchNavigation, sectionsOf, type NavItem } from './navigation';

/** Everything visible, for tests about structure rather than permissions. */
const showAll = () => true;

describe('filterNavigation', () => {
  it('hides entries the user cannot reach', () => {
    const items: NavItem[] = [
      {
        label: 'Employees',
        icon: 'pi',
        route: '/employees',
        permissions: ['employee.profile.view'],
      },
      {
        label: 'Payroll',
        icon: 'pi',
        route: '/payroll',
        permissions: ['payroll.run.view'],
      },
    ];

    const visible = filterNavigation(
      items,
      (item) => item.permissions?.includes('employee.profile.view') ?? true,
    );

    expect(visible.map((item) => item.label)).toEqual(['Employees']);
  });

  it('drops a group once all of its children are hidden', () => {
    // An "Administration" heading that opens onto nothing is worse than no heading at all.
    const items: NavItem[] = [
      {
        label: 'Administration',
        icon: 'pi',
        children: [
          {
            label: 'Users',
            icon: 'pi',
            route: '/admin/users',
            permissions: ['admin.user.view'],
          },
          {
            label: 'Roles',
            icon: 'pi',
            route: '/admin/roles',
            permissions: ['admin.role.view'],
          },
        ],
      },
    ];

    const visible = filterNavigation(
      items,
      (item) => item.children !== undefined,
    );

    expect(visible).toEqual([]);
  });

  it('keeps a group when at least one child survives', () => {
    const items: NavItem[] = [
      {
        label: 'Administration',
        icon: 'pi',
        children: [
          {
            label: 'Users',
            icon: 'pi',
            route: '/admin/users',
            permissions: ['admin.user.view'],
          },
          {
            label: 'Roles',
            icon: 'pi',
            route: '/admin/roles',
            permissions: ['admin.role.view'],
          },
        ],
      },
    ];

    const visible = filterNavigation(
      items,
      (item) => item.children !== undefined || item.label === 'Users',
    );

    expect(visible).toHaveLength(1);
    expect(visible[0].children?.map((child) => child.label)).toEqual(['Users']);
  });

  it('leaves the source manifest untouched', () => {
    // The manifest is a module-level constant shared by every user in the tab.
    const before = JSON.stringify(NAVIGATION);

    filterNavigation(NAVIGATION, () => false);

    expect(JSON.stringify(NAVIGATION)).toEqual(before);
  });

  it('gives an employee with only self-service permissions a short menu', () => {
    const selfServiceOnly = new Set([
      'self.profile.view',
      'self.attendance.view',
      'self.leave.view',
    ]);

    const visible = filterNavigation(
      NAVIGATION,
      (item) =>
        item.permissions === undefined ||
        item.permissions.some((permission) => selfServiceOnly.has(permission)),
    );

    const labels = visible.map((item) => item.label);
    expect(labels).toContain('Dashboard');
    expect(labels).toContain('My Profile & Documents');
    expect(labels).toContain('My Time & Leave');
    // Nothing administrative leaks into an employee's sidebar.
    expect(labels).not.toContain('Settings');
    expect(labels).not.toContain('Finance & Accounts');
  });

  it('shows an account without an employee record no self-service areas, since every page there needs one', () => {
    const visible = filterNavigation(NAVIGATION, (item) => item.needsEmployee !== true);

    for (const label of ['My Profile & Documents', 'My Time & Leave', 'My Pay & Benefits', 'My Appraisal', 'My Growth', 'My Workplace']) {
      expect(visible.find((item) => item.label === label), label).toBeUndefined();
    }
  });

  it('shows every top-level area to a user who can do everything', () => {
    const visible = filterNavigation(NAVIGATION, showAll);

    expect(visible.map((item) => item.label)).toEqual(
      NAVIGATION.map((item) => item.label),
    );
  });

  it('never shows a module that has not been built, whatever the permissions', () => {
    // Planned entries have no route behind them yet; an organisation licensed for everything
    // must still not be offered a link to a page that does not exist.
    const visible = filterNavigation(NAVIGATION, isBuilt);

    // Team pages reuse the routes of the organisation pages they narrow, so they add none of their own.
    const reachable = (items: readonly NavItem[]): string[] =>
      items.filter((item) => item.reach !== 'team').flatMap((item) => [...(item.route ? [item.route] : []), ...reachable(item.children ?? [])]);

    expect(reachable(visible)).toEqual([
      '/dashboard',
      '/approvals',
      '/me/profile',
      '/me/documents',
      '/me/assets',
      '/me/policies',
      '/me/preferences',
      '/me/attendance',
      '/me/leave',
      '/me/check-ins',
      '/me/payslips',
      '/me/tax-declaration',
      '/me/compensation',
      '/me/benefits',
      '/me/expenses',
      '/me/loans',
      '/me/goals',
      '/me/reviews',
      '/me/feedback',
      '/me/skills',
      '/me/career',
      '/me/rewards',
      '/me/rewards/cabinet',
      '/me/rewards/give',
      '/me/rewards/store',
      '/me/rewards/points',
      '/rewards',
      '/rewards/approvals',
      '/rewards/redemptions',
      '/rewards/catalogue',
      '/rewards/medals',
      '/rewards/programme',
      '/me/onboarding',
      '/me/jobs',
      '/me/interviews',
      '/me/surveys',
      '/me/separation',
      '/me/tickets',
      '/helpdesk',
      '/team',
      '/team/attendance',
      '/team/leave',
      '/employees',
      '/employees/org-chart',
      '/org/structure',
      '/onboarding',
      '/attendance',
      '/leave/requests',
      '/skills',
      '/career',
      '/engagement',
      '/engagement/anniversaries',
      '/engagement/birthdays',
      '/policies',
      '/performance',
      '/goals',
      '/performance/pips',
      '/career/promotions',
      '/career/succession',
      '/me/learning',
      '/learning',
      '/learning/courses',
      '/learning/enrollments',
      '/learning/certificates',
      '/workforce/requests',
      '/recruitment/requirements',
      '/recruitment/candidates',
      '/recruitment/interviews',
      '/recruitment/offers',
      '/recruitment/referrals',
      '/recruitment/analytics',
      '/payroll',
      '/payroll/runs',
      '/payroll/salaries',
      '/payroll/inputs',
      '/loans',
      '/payroll/payslips',
      '/payroll/declarations',
      '/compensation/revisions',
      '/compensation/variable-pay',
      '/compensation/equity',
      '/expenses',
      '/projects/financials',
      '/compliance',
      '/compliance/filings',
      '/compliance/registrations',
      '/finance/currency-rates',
      '/invoicing',
      '/invoicing/approvals',
      '/invoicing/queue',
      '/invoicing/invoices',
      '/invoicing/monthly',
      '/assets/it',
      '/assets/admin',
      '/assets/locations',
      '/documents',
      '/separation',
      '/separation/clearance',
      '/separation/offboarding',
      '/separation/disciplinary',
      '/separation/absconding',
      '/separation/retrenchment',
      '/separation/analytics',
      '/crm',
      '/crm/forecast',
      '/crm/inbound',
      '/crm/leads',
      '/crm/pipeline',
      '/crm/feed',
      '/crm/presales',
      '/crm/proposals',
      '/crm/handovers',
      '/crm/settings/stages',
      '/crm/settings/scoring',
      '/crm/settings/connections',
      '/crm/campaigns',
      '/crm/audiences',
      '/crm/templates',
      '/crm/sequences',
      '/crm/companies',
      '/crm/duplicates',
      '/crm/marketing-settings',
      '/crm/suppression',
      '/sales/bookings',
      '/sales/bookings/new',
      '/sales/approvals',
      '/sales/milestones',
      '/sales/form-fields',
      '/clients',
      '/clients/projects',
      '/clients/partners',
      '/clients/contacts',
      '/contracts',
      '/clients/lists',
      '/projects',
      '/projects/milestones',
      '/projects/portfolio',
      '/projects/service-levels',
      '/projects/documents',
      '/projects/check-in-review',
      '/projects/resource-performance',
      '/resources',
      '/resources/requests',
      '/resources/calendar',
      '/resources/capacity',
      '/resources/bench',
      '/resources/utilization',
      '/resources/transfers',
      '/analytics',
      '/calendar',
      '/ai',
      '/settings',
      '/org/companies',
      '/org/cost-centers',
      '/org/business-units',
      '/org/departments',
      '/org/locations',
      '/org/roles',
      '/org/designations',
      '/org/levels',
      '/attendance/shifts',
      '/leave/types',
      '/leave/policies',
      '/leave/policy-assignment',
      '/leave/holidays',
      '/payroll/settings',
      '/payroll/structures',
      '/compensation/bands',
      '/loans/types',
      '/compliance/rules',
      '/recruitment/settings',
      '/onboarding/templates',
      '/separation/policy',
      '/separation/offboarding-checklists',
      '/separation/exit-survey',
      '/projects/settings',
      '/projects/activity-tracking',
      '/admin/master-data',
      '/helpdesk/setup',
      '/assets/categories',
      '/admin/users',
      '/admin/roles',
      '/admin/access',
      '/admin/audit',
      '/admin/settings',
      '/engagement/banner',
      '/admin/data/imports',
      '/employees/import',
      '/admin/about',
      '/studio',
      '/studio/email-senders',
      '/admin/notifications',
      '/studio/email-log',
      '/studio/sending',
      '/admin/identity-providers',
      '/admin/password-policy',
      '/studio/connectors',
      '/studio/accounts',
      '/studio/automations',
      '/studio/deliveries',
      '/admin/workflows',
      '/studio/api-keys',
      '/help',
    ]);
  });

  it('names a milestone for every planned entry', () => {
    const plannedWithoutMilestone = (items: readonly NavItem[]): string[] =>
      items.flatMap((item) => [
        ...(item.planned && !item.milestone ? [item.label] : []),
        ...plannedWithoutMilestone(item.children ?? []),
      ]);

    expect(plannedWithoutMilestone(NAVIGATION)).toEqual([]);
  });
});

describe('locate', () => {
  const nav = filterNavigation(NAVIGATION, isBuilt);

  it('puts a top-level page in its own group', () => {
    const location = locate(nav, '/dashboard');
    expect(location?.group.label).toBe('Dashboard');
    expect(location?.entry).toBe(location?.group);
  });

  it('prefers the longest matching route', () => {
    const location = locate(nav, '/payroll/runs/123?tab=items');
    expect(location?.group.label).toBe('Finance & Accounts');
    expect(location?.entry.route).toBe('/payroll/runs');
  });

  it('does not let a shorter sibling route steal a page', () => {
    expect(locate(nav, '/me/leave')?.entry.route).toBe('/me/leave');
    expect(locate(nav, '/me/leavers')).toBeNull();
  });

  it('finds nothing for a page outside the navigation', () => {
    expect(locate(nav, '/feature-unavailable')).toBeNull();
  });
});

describe('isUnder', () => {
  it('matches the route itself and pages beneath it only', () => {
    expect(isUnder('/projects', '/projects')).toBe(true);
    expect(isUnder('/projects/', '/projects')).toBe(true);
    expect(isUnder('/projects/42#risks', '/projects')).toBe(true);
    expect(isUnder('/projects-archive', '/projects')).toBe(false);
  });
});

describe('moduleTabs', () => {
  it('offers tabs for every module with more than one page, however many it has', () => {
    const page = (label: string): NavItem => ({ label, icon: 'pi', route: `/${label}` });
    expect(moduleTabs({ label: 'One', icon: 'pi', children: [page('a')] })).toEqual([]);
    expect(moduleTabs({ label: 'Few', icon: 'pi', children: [page('a'), page('b')] })).toHaveLength(2);
    expect(moduleTabs({ label: 'Many', icon: 'pi', children: Array.from({ length: 20 }, (_, i) => page(`p${i}`)) })).toHaveLength(20);
    expect(moduleTabs(null)).toEqual([]);
  });
});

describe('department menus', () => {
  const nav = filterNavigation(NAVIGATION, isBuilt);
  const finance = nav.find((group) => group.label === 'Finance & Accounts')!;

  it('are in the agreed order among the top-level entries', () => {
    expect(nav.map((group) => group.label)).toEqual([
      'Dashboard', 'Approvals', 'My Profile & Documents', 'My Time & Leave', 'My Pay & Benefits', 'My Appraisal', 'My Growth', 'Star Reward', 'My Workplace', 'Helpdesk', 'My Team', 'HR Portal', 'Appraisal Admin', 'Learning & Development', 'Recruitment', 'Finance & Accounts', 'Invoicing', 'Inventory',
      'Exits', 'CRM', 'Marketing', 'Sales', 'Customers', 'Projects', 'Resources', 'Analytics', 'Calendar', 'AI Assistant', 'Settings', 'Studio', 'Help & Wiki',
    ]);
  });

  it('gather everything that talks to the outside world into Studio, right below Settings, every page a tab', () => {
    const studio = nav.find((group) => group.label === 'Studio')!;
    const settings = nav.find((group) => group.label === 'Settings')!;
    expect(sectionsOf(studio)).toHaveLength(1);
    expect(moduleTabs(studio, studio.children![0]).map((page) => page.label)).toEqual([
      'Overview', 'Email senders', 'Email templates', 'Email log', 'Text messages', 'Single sign-on', 'Password policy', 'Connectors', 'Work accounts', 'Automations', 'Automation log', 'Workflows', 'API keys',
    ]);
    expect(entryRoute(studio)).toBe('/studio');
    expect(locate(nav, '/admin/identity-providers')?.group.label).toBe('Studio');
    expect(locate(nav, '/studio/email-log')?.group.label).toBe('Studio');
    expect(settings.children!.map((page) => page.route)).not.toContain('/admin/notifications');
  });

  it('give the helpdesk its own app: one’s own tickets and the agents’ desk', () => {
    const helpdesk = nav.find((group) => group.label === 'Helpdesk')!;
    expect(helpdesk.children!.map((page) => page.route)).toEqual(['/me/tickets', '/helpdesk']);
    expect(locate(nav, '/me/tickets/new')?.group.label).toBe('Helpdesk');
    expect(locate(nav, '/helpdesk/tickets/42')?.group.label).toBe('Helpdesk');
  });

  it('give every page a heading', () => {
    for (const label of ['Finance & Accounts', 'Inventory']) {
      expect(nav.find((group) => group.label === label)!.children!.every((page) => page.heading), label).toBe(true);
    }
  });

  it('list Recruitment as one flat run, with every page as a tab', () => {
    const recruitment = nav.find((group) => group.label === 'Recruitment')!;
    const requests = recruitment.children!.find((page) => page.route === '/workforce/requests')!;
    expect(recruitment.children!.some((page) => page.heading)).toBe(false);
    expect(sectionsOf(recruitment)).toHaveLength(1);
    expect(moduleTabs(recruitment, requests).map((page) => page.label)).toEqual([
      'Manpower requests', 'Requirements', 'Candidates', 'Interviews', 'Offers', 'Referrals & incentives', 'Recruitment analytics',
    ]);
    expect(locate(nav, '/recruitment/candidates/42')?.group.label).toBe('Recruitment');
  });

  it('gather the appraisal into its own menus: the employee’s side and HR’s side', () => {
    const routesOf = (label: string): (string | undefined)[] => nav.find((group) => group.label === label)!.children!.map((page) => page.route);
    expect(routesOf('My Appraisal')).toEqual(['/me/goals', '/me/reviews', '/me/feedback']);
    expect(routesOf('Appraisal Admin')).toEqual(['/performance', '/goals', '/performance/pips', '/career/promotions', '/career/succession']);
    expect(routesOf('My Growth')).not.toContain('/me/reviews');
    expect(routesOf('HR Portal')).not.toContain('/performance');
    expect(locate(nav, '/performance/cycles/42')?.group.label).toBe('Appraisal Admin');
  });

  it('gather learning into Learning & Development, where an employee sees only their own courses', () => {
    const learning = nav.find((group) => group.label === 'Learning & Development')!;
    expect(learning.children!.map((page) => page.route)).toEqual(['/me/learning', '/learning', '/learning/courses', '/learning/enrollments', '/learning/certificates']);
    expect(nav.find((group) => group.label === 'My Growth')!.children!.map((page) => page.route)).not.toContain('/me/learning');
    expect(locate(nav, '/learning/courses')?.group.label).toBe('Learning & Development');

    const employee = filterNavigation(NAVIGATION, (item) => isBuilt(item) && (item.permissions === undefined || item.permissions.includes('self.learning.view')));
    expect(employee.find((group) => group.label === 'Learning & Development')?.children?.map((page) => page.label)).toEqual(['My learning']);
  });

  it('gather rewards into Star Reward: the Wall of Fame and own pages first, then the programme team pages', () => {
    const star = nav.find((group) => group.label === 'Star Reward')!;
    expect(star.children!.map((page) => page.route)).toEqual([
      '/me/rewards',
      '/me/rewards/cabinet',
      '/me/rewards/give',
      '/me/rewards/store',
      '/me/rewards/points',
      '/rewards',
      '/rewards/approvals',
      '/rewards/redemptions',
      '/rewards/catalogue',
      '/rewards/medals',
      '/rewards/programme',
    ]);
    expect(nav.find((group) => group.label === 'HR Portal')!.children!.map((page) => page.route)).not.toContain('/rewards');
    expect(nav.find((group) => group.label === 'My Growth')!.children!.map((page) => page.route)).not.toContain('/me/rewards');
    expect(locate(nav, '/rewards/medals')?.group.label).toBe('Star Reward');

    const employee = filterNavigation(NAVIGATION, (item) => isBuilt(item) && (item.permissions === undefined || item.permissions.includes('self.reward.view')));
    expect(employee.find((group) => group.label === 'Star Reward')?.children?.map((page) => page.label)).toEqual(['Wall of Fame', 'My trophy cabinet', 'Rewards store', 'My points']);
  });

  it('list HR Portal as one flat run, with every page as a tab', () => {
    const hr = nav.find((group) => group.label === 'HR Portal')!;
    const attendance = hr.children!.find((page) => page.route === '/attendance')!;
    expect(hr.children!.some((page) => page.heading)).toBe(false);
    expect(sectionsOf(hr)).toHaveLength(1);
    expect(sectionsOf(hr)[0]!.label).toBeUndefined();
    expect(moduleTabs(hr, attendance)).toBe(hr.children);
    expect(attendance.settingsSection).toBe('time');
  });

  it('offer every page of the menu as tabs, wherever one stands', () => {
    const salaries = finance.children!.find((page) => page.route === '/payroll/salaries')!;
    const routes = moduleTabs(finance, salaries).map((page) => page.route);
    expect(routes).toEqual(finance.children!.map((page) => page.route));
    expect(routes).not.toContain('/invoicing');
    expect(moduleTabs(finance, finance.children!.find((page) => page.route === '/expenses'))).toEqual(moduleTabs(finance, salaries));
  });

  it('give invoicing its own menu, every page a tab, invoices kept inside it', () => {
    const invoicing = nav.find((group) => group.label === 'Invoicing')!;
    expect(moduleTabs(invoicing, invoicing.children![0]).map((page) => page.label)).toEqual(['Invoice Inbox', 'Billing approvals', 'Billing queue', 'Invoices', 'Monthly billing']);
    expect(entryRoute(invoicing)).toBe('/invoicing');
    expect(locate(nav, '/invoicing/invoices/42/edit')?.entry.route).toBe('/invoicing/invoices');
    expect(locate(nav, '/invoicing/queue')?.entry.route).toBe('/invoicing/queue');
  });

  it('give marketing its own app, one flat run of tabs, its pages keeping their /crm routes', () => {
    const marketing = nav.find((group) => group.label === 'Marketing')!;
    expect(marketing.children!.some((page) => page.heading)).toBe(false);
    expect(moduleTabs(marketing, marketing.children![0]).map((page) => page.route)).toEqual([
      '/crm/campaigns', '/crm/audiences', '/crm/templates', '/crm/sequences', '/crm/companies', '/crm/duplicates', '/crm/marketing-settings', '/crm/suppression',
    ]);
    expect(locate(nav, '/crm/campaigns/42')?.group.label).toBe('Marketing');
    expect(locate(nav, '/crm/suppression')?.group.label).toBe('Marketing');
    expect(locate(nav, '/crm/companies/7')?.entry.route).toBe('/crm/companies');
    expect(locate(nav, '/crm/companies/import')?.group.label).toBe('Marketing');
    expect(locate(nav, '/crm/leads')?.group.label).toBe('CRM');
  });

  it('give the CRM its own menu: six headings in order, every page a tab, detail pages kept inside', () => {
    const crm = nav.find((group) => group.label === 'CRM')!;
    expect(sectionsOf(crm).map((section) => section.label)).toEqual(['Overview', 'Leads', 'Deals', 'Presales', 'CRM settings']);
    expect(crm.children!.every((page) => page.heading)).toBe(true);
    const pipeline = crm.children!.find((page) => page.route === '/crm/pipeline')!;
    expect(moduleTabs(crm, pipeline).map((page) => page.route)).toEqual(crm.children!.map((page) => page.route));
    expect(entryRoute(crm)).toBe('/crm');
    expect(locate(nav, '/crm/pipeline/42')?.entry.route).toBe('/crm/pipeline');
    expect(locate(nav, '/crm/settings/scoring')?.entry.route).toBe('/crm/settings/scoring');
  });

  it('keep what a page needs from its plan after leaving its old module', () => {
    const invoicing = nav.find((group) => group.label === 'Invoicing')!;
    expect([invoicing.feature, invoicing.alsoNeedsFeature]).toEqual(['ProjectFinancials', 'Projects']);
    expect(finance.children!.find((page) => page.route === '/projects/financials')!.feature).toBe('ProjectFinancials');
    expect(finance.children!.find((page) => page.route === '/payroll/runs')!.feature).toBe('Payroll');
  });
});

describe('Settings', () => {
  const nav = filterNavigation(NAVIGATION, isBuilt);
  const settings = nav.find((group) => group.label === 'Settings')!;

  it('gathers every set-up page into one group, each in a known category', () => {
    const keys = new Set(SETTINGS_SECTIONS.map((section) => section.key));
    expect(settings.route).toBe('/settings');
    expect(settings.children!.length).toBeGreaterThan(30);
    expect(settings.children!.every((page) => page.section && keys.has(page.section))).toBe(true);
    // Each category has something in it, or its card would be an empty promise.
    expect([...keys].every((key) => settings.children!.some((page) => page.section === key))).toBe(true);
  });

  it('lists organization masters for those who can change them, while HR browses the structure from HR Portal', () => {
    const viewer = filterNavigation(NAVIGATION, (item) => isBuilt(item) && (item.permissions === undefined || item.permissions.includes('org.structure.view')));
    expect(viewer.find((group) => group.label === 'Settings')).toBeUndefined();
    // Everyone may read the structure (forms list departments from it), but that alone opens no HR Portal.
    expect(viewer.find((group) => group.label === 'HR Portal')).toBeUndefined();

    const hr = filterNavigation(NAVIGATION, (item) => isBuilt(item) && (item.permissions === undefined || item.permissions.includes('employee.profile.view')));
    expect(hr.find((group) => group.label === 'HR Portal')?.children?.map((page) => page.route)).toContain('/org/structure');
  });

  it('keeps set-up pages out of the modules, and every route in one place only', () => {
    // A team page shares its route with the organisation page it narrows; nobody is shown both.
    const routes = nav
      .flatMap((group) => [group.route, ...(group.children ?? []).filter((page) => page.reach !== 'team').map((page) => page.route)])
      .filter(Boolean);
    expect(new Set(routes).size).toBe(routes.length);
    expect(nav.find((group) => group.label === 'Organization')).toBeUndefined();
    expect(nav.find((group) => group.label === 'Finance & Accounts')!.children!.map((page) => page.route)).not.toContain('/payroll/settings');
  });

  it('points each module that gave up pages at their category', () => {
    for (const item of nav.flatMap((group) => [group, ...(group.children ?? [])]).filter((candidate) => candidate.settingsSection)) {
      expect(settings.children!.some((page) => page.section === item.settingsSection), item.label).toBe(true);
    }
  });

  it('shows the tabs of the current page’s category only, and none on the Settings home', () => {
    const departments = settings.children!.find((page) => page.route === '/org/departments')!;
    expect(moduleTabs(settings, departments).every((page) => page.section === 'organization')).toBe(true);
    expect(moduleTabs(settings, departments).length).toBe(8);
    expect(moduleTabs(settings, settings)).toEqual([]);
    expect(locate(nav, '/settings?section=time')?.entry).toBe(settings);
    expect(locate(nav, '/admin/roles/42')?.entry.section).toBe('access');
  });
});

describe('sectionsOf', () => {
  const nav = filterNavigation(NAVIGATION, isBuilt);

  it('gives an ordinary module one run of pages, without a caption', () => {
    const team = nav.find((group) => group.label === 'My Team')!;
    const sections = sectionsOf(team);
    expect(sections).toHaveLength(1);
    expect(sections[0]!.label).toBeUndefined();
    expect(sections[0]!.pages).toBe(team.children);
  });

  it('gives Settings one captioned run per category, in category order', () => {
    const sections = sectionsOf(nav.find((group) => group.label === 'Settings')!);
    expect(sections.map((section) => section.label)).toEqual(SETTINGS_SECTIONS.map((section) => section.label));
    expect(sections[0]!.pages.every((page) => page.section === 'organization')).toBe(true);
  });

  it('gives a department menu one captioned run per heading, in the order written', () => {
    const sections = sectionsOf(nav.find((group) => group.label === 'Inventory')!);
    expect(sections.map((section) => section.label)).toEqual(['Inventory & assets', 'Records']);
    expect(sections[1]!.pages.map((page) => page.label)).toEqual(['Documents']);
  });

  it('has nothing to list for a module that is a page itself', () => {
    expect(sectionsOf({ label: 'Dashboard', icon: 'pi', route: '/dashboard' })).toEqual([]);
  });
});

describe('filterMenu', () => {
  const nav = filterNavigation(NAVIGATION, isBuilt);

  it('keeps a module whose name matches whole, and otherwise only its matching pages', () => {
    const finance = filterMenu(nav, 'finance').find((group) => group.label === 'Finance & Accounts');
    expect(finance?.children).toBe(nav.find((group) => group.label === 'Finance & Accounts')!.children);

    const result = filterMenu(nav, 'payslip');
    expect(result.find((group) => group.label === 'My Pay & Benefits')?.children?.map((page) => page.label)).toEqual(['My payslips']);
    expect(result.find((group) => group.label === 'HR Portal')).toBeUndefined();
  });

  it('finds every page under a heading by the heading, as it did when the heading was a module', () => {
    const pages = filterMenu(nav, 'payroll').find((group) => group.label === 'Finance & Accounts')?.children?.map((page) => page.label);
    expect(pages).toEqual(expect.arrayContaining(['Salaries', 'Loans', 'Payslips']));
  });

  it('is the whole menu for an empty search and nothing for a term nothing matches', () => {
    expect(filterMenu(nav, '  ')).toBe(nav);
    expect(filterMenu(nav, 'zzz')).toEqual([]);
  });
});

describe('entryRoute', () => {
  it('opens a page directly and a module on its first page', () => {
    expect(entryRoute({ label: 'Dashboard', icon: 'pi', route: '/dashboard' })).toBe('/dashboard');
    expect(entryRoute({ label: 'Payroll', icon: 'pi', children: [{ label: 'Overview', icon: 'pi', route: '/payroll' }, { label: 'Runs', icon: 'pi', route: '/payroll/runs' }] })).toBe('/payroll');
    expect(entryRoute({ label: 'Empty', icon: 'pi', children: [] })).toBeUndefined();
  });

  it('gives every module in the manifest somewhere to go', () => {
    for (const item of NAVIGATION.filter(isBuilt)) {
      expect(entryRoute(item), item.label).toBeDefined();
    }
  });
});

describe('searchNavigation', () => {
  const visible = filterNavigation(NAVIGATION, isBuilt);

  it('shows every module and no pages before anything is typed', () => {
    const result = searchNavigation(visible, '  ');
    expect(result.apps).toEqual(visible);
    expect(result.pages).toEqual([]);
  });

  it('finds modules by name or short name, ignoring case', () => {
    expect(searchNavigation(visible, 'FINANCE').apps.map((item) => item.label)).toContain('Finance & Accounts');
    expect(searchNavigation(visible, 'invent').apps.map((item) => item.label)).toEqual(['Inventory']);
  });

  it('finds pages from two characters, each with its module', () => {
    expect(searchNavigation(visible, 'p').pages).toEqual([]);
    const pages = searchNavigation(visible, 'payslip').pages.map((match) => `${match.group.label} > ${match.page.label}`);
    expect(pages).toEqual(expect.arrayContaining(['My Pay & Benefits > My payslips', 'Finance & Accounts > Payslips']));
  });

  it('caps the pages it lists', () => {
    expect(searchNavigation(visible, 'my', 5).pages).toHaveLength(5);
  });

  it('finds nothing for a term nothing matches', () => {
    const result = searchNavigation(visible, 'zzz');
    expect(result.apps).toEqual([]);
    expect(result.pages).toEqual([]);
  });
});

// Captures the customer-demo screenshots from the running application, signed in as the demo personas.
//
//   node tools/demo/capture-screenshots.mjs [--only=dashboard,sales] [--base=http://localhost:4200] [--api=http://localhost:5101]
//
// Needs the app running (web proxying the API) and the demo organisation seeded
// (dotnet run --project tools/DevSeed -- --demo). Passwords are read from the operator's git-ignored
// credentials file (.local/demo/credentials.json, or GGGS_DEMO_CREDENTIALS); nothing is written back.
// Writes demo-assets/screenshots/<module>/<nn-name>.png at 1440x900 (2x pixel density) and
// demo-assets/screenshots/manifest.json with each page's console errors, failed API calls and empty states.
import { chromium } from 'playwright';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, '..', '..', '..');
const out = join(repo, 'demo-assets', 'screenshots');
const args = Object.fromEntries(process.argv.slice(2).map((arg) => arg.replace(/^--/, '').split('=')));
const BASE = args.base ?? process.env.DEMO_BASE ?? 'http://localhost:4200';
const ONLY = args.only ? args.only.split(',') : null;
// Optional: send the page's /bff and /api calls to another API (a side-by-side build) while the web app is served from BASE.
const API = args.api ?? process.env.DEMO_API ?? null;
const credentials = JSON.parse(readFileSync(process.env.GGGS_DEMO_CREDENTIALS ?? join(repo, '.local', 'demo', 'credentials.json'), 'utf8'));
const TENANT = credentials.tenantCode;
const persona = (key) => credentials.personas.find((item) => item.key === key) ?? (() => { throw new Error(`No persona ${key}`); })();

/**
 * Each screenshot: module folder, file name, route, who is signed in, and an optional step
 * ("first-row" opens the first record of a data table, "click:<text>" opens the record showing that text).
 */
const SHOTS = [
  { module: 'login', name: '01-sign-in', route: '/sign-in', as: null },
  { module: 'dashboard', name: '01-home-dashboard', route: '/dashboard', as: 'admin' },
  { module: 'dashboard', name: '02-executive-dashboard', route: '/analytics/executive', as: 'executive' },
  { module: 'company', name: '01-companies', route: '/org/companies', as: 'admin' },
  { module: 'company', name: '02-org-structure', route: '/org/structure', as: 'admin' },
  { module: 'company', name: '03-locations', route: '/org/locations', as: 'admin' },
  { module: 'employees', name: '01-directory', route: '/employees', as: 'hr' },
  { module: 'employees', name: '02-employee-360', route: '/employees', as: 'hr', step: 'first-row' },
  { module: 'employees', name: '03-org-chart', route: '/employees/org-chart', as: 'hr' },
  { module: 'time', name: '01-attendance', route: '/attendance', as: 'hr' },
  { module: 'time', name: '02-leave-requests', route: '/leave/requests', as: 'hr' },
  { module: 'customers', name: '01-clients', route: '/clients', as: 'sales' },
  { module: 'customers', name: '02-client-detail', route: '/clients', as: 'sales', step: 'click:Northwind Retail' },
  { module: 'customers', name: '03-contracts', route: '/contracts', as: 'sales' },
  { module: 'sales', name: '01-sales-bookings', route: '/sales/bookings', as: 'sales' },
  { module: 'crm', name: '01-sales-home', route: '/crm', as: 'sales' },
  { module: 'crm', name: '02-pipeline', route: '/crm/pipeline', as: 'sales' },
  { module: 'crm', name: '03-deal-detail', route: '/crm/pipeline', as: 'sales', step: 'click:Loan origination portal' },
  { module: 'crm', name: '04-leads', route: '/crm/leads', as: 'sales' },
  { module: 'crm', name: '05-inbound-queue', route: '/crm/inbound', as: 'sales' },
  { module: 'crm', name: '06-forecast', route: '/crm/forecast', as: 'sales' },
  { module: 'crm', name: '07-presales', route: '/crm/presales', as: 'sales' },
  { module: 'crm', name: '08-proposals', route: '/crm/proposals', as: 'sales' },
  { module: 'crm', name: '09-account-health', route: '/crm/health', as: 'sales' },
  { module: 'marketing', name: '01-campaigns', route: '/crm/campaigns', as: 'sales' },
  { module: 'marketing', name: '02-campaign-detail', route: '/crm/campaigns', as: 'sales', step: 'click:Retail replatform email series' },
  { module: 'marketing', name: '03-audiences', route: '/crm/audiences', as: 'sales' },
  { module: 'marketing', name: '04-templates', route: '/crm/templates', as: 'sales' },
  { module: 'marketing', name: '05-sequences', route: '/crm/sequences', as: 'sales' },
  { module: 'marketing', name: '06-prospect-database', route: '/crm/companies', as: 'sales' },
  { module: 'projects', name: '01-projects', route: '/projects', as: 'delivery' },
  { module: 'projects', name: '02-project-workspace', route: '/projects', as: 'delivery', step: 'click:Northwind commerce platform' },
  { module: 'projects', name: '03-portfolio', route: '/projects/portfolio', as: 'delivery' },
  { module: 'projects', name: '04-resource-utilization', route: '/resources/utilization', as: 'delivery' },
  { module: 'invoicing', name: '01-invoice-inbox', route: '/invoicing', as: 'finance' },
  { module: 'invoicing', name: '02-invoices', route: '/invoicing/invoices', as: 'finance' },
  { module: 'invoicing', name: '03-invoice-detail', route: '/invoicing/invoices', as: 'finance', step: 'click:AST/2610/0001' },
  { module: 'invoicing', name: '04-billing-queue', route: '/invoicing/queue', as: 'finance' },
  { module: 'finance', name: '01-project-financials', route: '/projects/financials', as: 'finance' },
  { module: 'finance', name: '02-payroll-overview', route: '/payroll', as: 'finance' },
  { module: 'finance', name: '03-payroll-runs', route: '/payroll/runs', as: 'finance' },
  { module: 'finance', name: '04-expenses', route: '/expenses', as: 'finance' },
  { module: 'assets', name: '01-it-assets', route: '/assets/it', as: 'it' },
  { module: 'recruitment', name: '01-requirements', route: '/recruitment/requirements', as: 'recruiter' },
  { module: 'recruitment', name: '02-candidates', route: '/recruitment/candidates', as: 'recruiter' },
  { module: 'reports', name: '01-analytics-home', route: '/analytics', as: 'admin' },
  { module: 'reports', name: '02-people-analytics', route: '/analytics/people', as: 'admin' },
  { module: 'reports', name: '03-payroll-analytics', route: '/analytics/payroll', as: 'admin' },
  { module: 'reports', name: '04-recruitment-analytics', route: '/recruitment/analytics', as: 'recruiter' },
  { module: 'users-roles', name: '01-users', route: '/admin/users', as: 'admin' },
  { module: 'users-roles', name: '02-roles', route: '/admin/roles', as: 'admin' },
  { module: 'users-roles', name: '03-audit-log', route: '/admin/audit', as: 'admin' },
  { module: 'self-service', name: '01-my-profile', route: '/me/profile', as: 'employee' },
  { module: 'self-service', name: '02-my-leave', route: '/me/leave', as: 'employee' },
];

/** Sends a context's API traffic to API when one is given; cookies are per host, so the session carries over. */
async function routeApi(context) {
  if (!API) return;
  await context.route(/\/(bff|api|connect)\//, (route) => {
    const url = new URL(route.request().url());
    route.continue({ url: API + url.pathname + url.search });
  });
}

async function signIn(browser, key) {
  const account = persona(key);
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  await routeApi(context);
  const page = await context.newPage();
  page.setDefaultTimeout(120000);
  for (let attempt = 1; attempt <= 3; attempt++) {
    await page.goto(`${BASE}/sign-in`, { waitUntil: 'domcontentloaded' });
    await fillSignIn(page, account.email);
    await page.fill('input[formcontrolname=password]', account.password);
    await page.click('button[type=submit]');
    const ok = await page.waitForURL((url) => !url.pathname.startsWith('/sign-in'), { timeout: 30000 }).then(() => true, () => false);
    if (ok) {
      const state = await context.storageState();
      await context.close();
      return state;
    }
    await page.waitForTimeout(20000); // sign-in is rate limited; wait and retry
  }
  throw new Error(`Sign-in failed for persona ${key}`);
}

/** The sign-in page remembers the organisation; a remembered one shows "Change" instead of the field. */
async function fillSignIn(page, email) {
  const change = page.getByRole('button', { name: /change/i });
  if (await change.isVisible().catch(() => false)) await change.click();
  await page.fill('input[formcontrolname=tenantCode]', TENANT);
  await page.fill('input[formcontrolname=email]', email);
}

async function settle(page) {
  await page.waitForLoadState('networkidle', { timeout: 20000 }).catch(() => {});
  await page.locator('gggs-skeleton').first().waitFor({ state: 'detached', timeout: 15000 }).catch(() => {});
  await page.waitForTimeout(1500);
}

async function openByText(page, text) {
  const before = page.url();
  await page.locator('#main-content').getByText(text, { exact: true }).first().click().catch(() => {});
  await page.waitForURL((url) => url.href !== before, { timeout: 15000 }).catch(() => {});
  return page.url() !== before;
}

async function openFirstRow(page) {
  const row = page.locator('#main-content .p-datatable-tbody > tr:not(.p-datatable-emptymessage)').first();
  const before = page.url();
  if (await row.count()) {
    const link = row.locator('a[href^="/"]').first();
    if (await link.count()) await link.click();
    else await row.click({ position: { x: 24, y: 14 } });
    await page.waitForURL((url) => url.href !== before, { timeout: 15000 }).catch(() => {});
  }
  return page.url() !== before;
}

const browser = await chromium.launch({ channel: 'chrome' });
const states = {};
const manifest = [];
for (const shot of SHOTS.filter((item) => !ONLY || ONLY.includes(item.module))) {
  if (shot.as && !states[shot.as]) states[shot.as] = await signIn(browser, shot.as);
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2, storageState: shot.as ? states[shot.as] : undefined });
  await routeApi(context);
  const page = await context.newPage();
  page.setDefaultTimeout(120000);
  const consoleErrors = [];
  const failedCalls = [];
  page.on('console', (message) => message.type() === 'error' && consoleErrors.push(message.text().slice(0, 300)));
  page.on('pageerror', (error) => consoleErrors.push(`PAGEERROR ${error.message}`.slice(0, 300)));
  page.on('response', (response) => {
    const url = new URL(response.url());
    if (url.pathname.startsWith('/api/') && response.status() >= 400) failedCalls.push(`${response.status()} ${response.request().method()} ${url.pathname}`);
  });

  await page.goto(BASE + shot.route, { waitUntil: 'domcontentloaded' });
  await settle(page);
  if (!shot.as) await fillSignIn(page, persona('admin').email);
  let opened = true;
  if (shot.step === 'first-row') {
    opened = await openFirstRow(page);
    await settle(page);
  } else if (shot.step?.startsWith('click:')) {
    opened = await openByText(page, shot.step.slice(6));
    await settle(page);
  }

  const folder = join(out, shot.module);
  mkdirSync(folder, { recursive: true });
  const file = join(folder, `${shot.name}.png`);
  await page.screenshot({ path: file });
  const emptyStates = await page.locator('#main-content gggs-empty-state:visible').count().catch(() => 0);
  const entry = { module: shot.module, file: relative(repo, file).replaceAll('\\', '/'), route: shot.route, finalUrl: new URL(page.url()).pathname, persona: shot.as, step: shot.step ?? null, opened, emptyStates, consoleErrors, failedCalls };
  manifest.push(entry);
  console.log(`${entry.file}  empty=${emptyStates} errors=${consoleErrors.length} failed=${failedCalls.length}${opened ? '' : ' (row not opened)'}`);
  await context.close();
}

await browser.close();
// A partial run (--only) replaces its own entries and keeps the rest.
const order = (entry) => SHOTS.findIndex((shot) => entry.file.endsWith(`/${shot.module}/${shot.name}.png`));
const manifestFile = join(out, 'manifest.json');
const previous = existsSync(manifestFile) ? JSON.parse(readFileSync(manifestFile, 'utf8')).shots ?? [] : [];
const shots = [...previous.filter((entry) => !manifest.some((fresh) => fresh.file === entry.file)), ...manifest]
  .sort((x, y) => order(x) - order(y));
writeFileSync(manifestFile, JSON.stringify({ capturedAt: new Date().toISOString(), base: BASE, tenant: TENANT, viewport: '1440x900 @2x', shots }, null, 2));

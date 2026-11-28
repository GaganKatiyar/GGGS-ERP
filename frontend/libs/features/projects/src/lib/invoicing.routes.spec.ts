import { describe, expect, it } from 'vitest';
import { INVOICING_ROUTES, PROJECTS_ROUTES } from './projects.routes';

describe('invoicing routes', () => {
  it('send every old billing and invoice address to Invoicing', () => {
    const redirects = Object.fromEntries(PROJECTS_ROUTES.filter((route) => route.redirectTo && String(route.redirectTo).startsWith('/invoicing')).map((route) => [route.path, route.redirectTo]));
    expect(redirects).toEqual({
      'billing-approvals': '/invoicing/approvals',
      billing: '/invoicing/queue',
      'billing/monthly': '/invoicing/monthly',
      'invoice-inbox': '/invoicing',
      invoices: '/invoicing/invoices',
      'invoices/:invoiceId/edit': '/invoicing/invoices/:invoiceId/edit',
      'invoices/:invoiceId': '/invoicing/invoices/:invoiceId',
    });
    expect(PROJECTS_ROUTES.filter((route) => String(route.redirectTo ?? '').startsWith('/invoicing')).every((route) => route.pathMatch === 'full')).toBe(true);
  });

  it('serve every Invoicing page', () => {
    expect(INVOICING_ROUTES.map((route) => route.path)).toEqual(['', 'approvals', 'queue', 'invoices', 'invoices/:invoiceId/edit', 'invoices/:invoiceId', 'monthly']);
    expect(INVOICING_ROUTES.every((route) => route.component)).toBe(true);
  });
});

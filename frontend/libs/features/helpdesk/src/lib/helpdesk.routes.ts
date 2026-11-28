import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { HelpdeskPage } from './helpdesk-dashboard';
import { HelpdeskSetupPage } from './helpdesk-setup';
import { MyTicketsPage } from './my-tickets';
import { TicketPage } from './ticket-page';

/** Lazily loaded by the shell at `/helpdesk/*`. */
export const HELPDESK_ROUTES: Routes = [
  { path: '', component: HelpdeskPage, title: 'Helpdesk', ...withPermissions(['helpdesk.ticket.view']) },
  { path: 'setup', component: HelpdeskSetupPage, title: 'Helpdesk setup', ...withPermissions(['helpdesk.category.manage']) },
  { path: 'tickets/:id', component: TicketPage, title: 'Ticket' },
];

/** Lazily loaded by the shell at `/me/tickets`. */
export const MY_TICKETS_ROUTES: Routes = [
  { path: '', component: MyTicketsPage, title: 'My tickets' },
  // Opens the list with the raise form already showing.
  { path: 'new', component: MyTicketsPage, title: 'Raise a ticket', data: { raise: true } },
  { path: ':id', component: TicketPage, title: 'Ticket' },
];

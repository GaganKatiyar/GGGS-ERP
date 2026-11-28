import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { ClientDetailPage } from './client-detail-page';
import { ClientsPage } from './clients-page';
import { ContactsPage } from './contacts-page';
import { ContractsPage } from './contracts-page';
import { CustomerListsPage } from './customer-lists-page';
import { CustomerProjectsPage } from './customer-projects-page';
import { PartnersPage } from './partners-page';

/** Lazily loaded by the shell at `/clients/*` (shown as Customers). */
export const CLIENTS_ROUTES: Routes = [
  { path: '', component: ClientsPage, title: 'Customers' },
  { path: 'projects', component: CustomerProjectsPage, title: 'Customer projects', ...withPermissions(['project.project.view']) },
  { path: 'partners', component: PartnersPage, title: 'Partners' },
  { path: 'lists', component: CustomerListsPage, title: 'Customer lists' },
  { path: 'contacts', component: ContactsPage, title: 'Customer contacts' },
  { path: ':id', component: ClientDetailPage, title: 'Customer' },
];

/** Lazily loaded by the shell at `/contracts`. */
export const CONTRACTS_ROUTES: Routes = [{ path: '', component: ContractsPage, title: 'Contracts', ...withPermissions(['contract.contract.view']) }];

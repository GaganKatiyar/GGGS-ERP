import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { ApprovalsPage } from './approvals-page';
import { BookedSalesPage } from './booked-sales-page';
import { BillingMilestonesPage } from './billing-milestones-page';
import { BookingPage } from './booking-page';
import { FormFieldsPage } from './form-fields-page';

const ANY_SALES = ['sales.booking.create', 'sales.booking.view-all', 'sales.booking.approve'];

/** Lazily loaded by the shell at `/sales/*`. */
export const SALES_ROUTES: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'bookings' },
  { path: 'bookings', component: BookedSalesPage, title: 'Booked sales', ...withPermissions(ANY_SALES) },
  { path: 'bookings/new', component: BookingPage, title: 'Add booking', ...withPermissions(['sales.booking.create']) },
  { path: 'bookings/:id', component: BookingPage, title: 'Booking', ...withPermissions(ANY_SALES) },
  { path: 'approvals', component: ApprovalsPage, title: 'Sales approvals', ...withPermissions(['sales.booking.approve']) },
  { path: 'milestones', component: BillingMilestonesPage, title: 'Billing milestones', ...withPermissions(ANY_SALES) },
  { path: 'form-fields', component: FormFieldsPage, title: 'Booking form fields', ...withPermissions(['admin.custom-field.manage']) },
];

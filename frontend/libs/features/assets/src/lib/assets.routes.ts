import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { MyAssetsPage } from './assets-pages';
import { CategoriesPage, ItemRedirect } from './categories-page';
import { InventoryPage } from './inventory-page';
import { LocationsPage } from './locations-page';

/** Lazily loaded by the shell at `/assets/*`: IT equipment and Admin inventory share the register. */
export const ASSETS_ROUTES: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'it' },
  { path: 'it', component: InventoryPage, title: 'IT equipment', data: { module: 'It' }, ...withPermissions(['asset.asset.view']) },
  { path: 'admin', component: InventoryPage, title: 'Admin inventory', data: { module: 'Admin' }, ...withPermissions(['asset.asset.view']) },
  { path: 'locations', component: LocationsPage, title: 'Locations', ...withPermissions(['asset.asset.view']) },
  { path: 'categories', component: CategoriesPage, title: 'Inventory categories', ...withPermissions(['asset.asset.view']) },
  { path: ':id', component: ItemRedirect, title: 'Item', ...withPermissions(['asset.asset.view']) },
];

/** Lazily loaded by the shell at `/me/assets`. */
export const MY_ASSETS_ROUTES: Routes = [{ path: '', component: MyAssetsPage, title: 'My assets' }];

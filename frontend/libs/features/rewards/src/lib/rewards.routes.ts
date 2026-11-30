import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { RewardsApprovalsPage } from './approvals-page';
import { CabinetPage } from './cabinet-page';
import { RewardsCataloguePage } from './catalogue-page';
import { GivePage } from './give-page';
import { RewardsMedalsPage } from './medals-page';
import { RewardsOverviewPage } from './overview-page';
import { PointsPage } from './points-page';
import { RewardsProgrammePage } from './programme-page';
import { RewardsRedemptionsPage } from './redemptions-page';
import { StorePage } from './store-page';
import { WallPage } from './wall-page';

/** Lazily loaded by the shell at `/rewards`: the programme team's pages. */
export const REWARDS_ROUTES: Routes = [
  { path: '', component: RewardsOverviewPage, title: 'Programme overview', ...withPermissions(['reward.recognition.view', 'reward.program.manage']) },
  { path: 'approvals', component: RewardsApprovalsPage, title: 'Reward approvals', ...withPermissions(['reward.recognition.view']) },
  { path: 'redemptions', component: RewardsRedemptionsPage, title: 'Redemptions', ...withPermissions(['reward.redemption.manage']) },
  { path: 'catalogue', component: RewardsCataloguePage, title: 'Catalogue', ...withPermissions(['reward.catalog.manage', 'reward.catalog.view']) },
  { path: 'medals', component: RewardsMedalsPage, title: 'Medals & awards', ...withPermissions(['reward.program.manage']) },
  { path: 'programme', component: RewardsProgrammePage, title: 'Rules & budgets', ...withPermissions(['reward.program.manage']) },
  // The old recognition list, still linked from approval requests raised before the Wall of Fame.
  { path: 'recognitions', redirectTo: 'approvals', pathMatch: 'full' },
];

/** Lazily loaded by the shell at `/me/rewards`: everyone's own pages. */
export const MY_REWARDS_ROUTES: Routes = [
  { path: '', component: WallPage, title: 'Wall of Fame' },
  { path: 'cabinet', component: CabinetPage, title: 'My trophy cabinet', ...withPermissions(['self.reward.view']) },
  { path: 'give', component: GivePage, title: 'Give a star', ...withPermissions(['self.recognition.give']) },
  { path: 'store', component: StorePage, title: 'Rewards store', ...withPermissions(['self.reward.view']) },
  { path: 'points', component: PointsPage, title: 'My points', ...withPermissions(['self.reward.view']) },
];

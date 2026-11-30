import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ApiError } from '@gggs/core/http';
import type {
  ActivityKind, CampaignStatus, CampaignType, EstimateStatus, HandoverStatus, LeadStatus, LifecycleStage, PresalesStatus, ProposalStatus, ScoringRuleKind,
  SequenceStepKind, TicketPriority, TicketStatus,
} from './crm-models';

/** The API's message when there is one, otherwise the fallback. */
export function errorText(error: unknown, fallback: string): string {
  return error instanceof ApiError ? error.message : fallback;
}

/** A compact amount: "₹42.5 L", "₹1.2 Cr" in rupees; "$1.2M", "$42K" elsewhere. */
export function money(value: number | null | undefined, currency = 'INR'): string {
  const amount = value ?? 0;
  if (currency === 'INR') {
    const trim = (n: number, digits: number): string => n.toFixed(digits).replace(/\.0+$/, '').replace(/(\.\d*?)0+$/, '$1');
    if (Math.abs(amount) >= 1e7) {
      return `₹${trim(amount / 1e7, 2)} Cr`;
    }

    return Math.abs(amount) >= 1e5 ? `₹${trim(amount / 1e5, 1)} L` : `₹${Math.round(amount).toLocaleString('en-IN')}`;
  }

  try {
    return amount.toLocaleString('en-US', { style: 'currency', currency, notation: Math.abs(amount) >= 1e5 ? 'compact' : 'standard', maximumFractionDigits: Math.abs(amount) >= 1e5 ? 1 : 0 });
  } catch {
    return `${currency} ${Math.round(amount).toLocaleString('en-US')}`;
  }
}

/** The whole amount, for documents and forms: "₹42,46,000". */
export function fullMoney(value: number | null | undefined, currency = 'INR'): string {
  const amount = value ?? 0;
  try {
    return amount.toLocaleString(currency === 'INR' ? 'en-IN' : 'en-US', { style: 'currency', currency, maximumFractionDigits: 0 });
  } catch {
    return `${currency} ${Math.round(amount)}`;
  }
}

export function shortDate(iso: string | null | undefined): string {
  if (!iso) {
    return '—';
  }

  const date = new Date(iso.length <= 10 ? `${iso}T00:00:00` : iso);
  const sameYear = date.getFullYear() === new Date().getFullYear();
  return date.toLocaleDateString('en-GB', sameYear ? { day: 'numeric', month: 'short' } : { day: 'numeric', month: 'short', year: 'numeric' });
}

/** "just now", "12 min ago", "3 h ago", "yesterday", else the date. */
export function relative(iso: string): string {
  const minutes = Math.round((Date.now() - new Date(iso).getTime()) / 60000);
  if (minutes < 1) {
    return 'just now';
  }

  if (minutes < 60) {
    return `${minutes} min ago`;
  }

  if (minutes < 24 * 60) {
    return `${Math.round(minutes / 60)} h ago`;
  }

  return minutes < 48 * 60 ? 'yesterday' : shortDate(iso);
}

export function today(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

export function addDays(iso: string, days: number): string {
  const [year = 1970, month = 1, day = 1] = iso.split('-').map(Number);
  const date = new Date(year, month - 1, day + days);
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

/** "AM" for "Arjun Mehta". */
export function initials(name: string | null | undefined): string {
  return (name ?? '?').split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part.charAt(0).toUpperCase()).join('') || '?';
}

export const LIFECYCLE: readonly LifecycleStage[] = ['Raw', 'Verified', 'Targeted', 'Lead', 'Opportunity', 'Customer', 'Churned', 'Disqualified'];
export const LIFECYCLE_TONE: Readonly<Record<LifecycleStage, string>> = {
  Raw: '', Verified: 'info', Targeted: 'info', Lead: 'warn', Opportunity: 'red', Customer: 'ok', Churned: 'bad', Disqualified: 'bad',
};

export const LEAD_STATUSES: readonly LeadStatus[] = ['New', 'AttemptedContact', 'Contacted', 'Interested', 'Qualified', 'Nurturing', 'Converted', 'Disqualified'];
export const LEAD_LABEL: Readonly<Record<LeadStatus, string>> = {
  New: 'New', AttemptedContact: 'Attempted contact', Contacted: 'Contacted', Interested: 'Interested', Qualified: 'Qualified', Nurturing: 'Nurturing',
  Converted: 'Converted', Disqualified: 'Disqualified',
};
export const LEAD_TONE: Readonly<Record<LeadStatus, string>> = {
  New: 'info', AttemptedContact: '', Contacted: '', Interested: 'warn', Qualified: 'ok', Nurturing: '', Converted: 'ok', Disqualified: 'bad',
};

export const ACTIVITY_LABEL: Readonly<Record<ActivityKind, string>> = { Call: 'Call', Email: 'Email', Meeting: 'Meeting', Note: 'Note', Task: 'Task', Update: 'Update' };
export const ACTIVITY_ICON: Readonly<Record<ActivityKind, string>> = {
  Call: 'pi pi-phone', Email: 'pi pi-envelope', Meeting: 'pi pi-users', Note: 'pi pi-file-edit', Task: 'pi pi-check-square', Update: 'pi pi-history',
};

export const PRIORITIES: readonly TicketPriority[] = ['Urgent', 'High', 'Normal', 'Low'];
export const PRIORITY_TONE: Readonly<Record<TicketPriority, string>> = { Urgent: 'bad', High: 'warn', Normal: '', Low: '' };

export const PRESALES_STATUSES: readonly PresalesStatus[] = ['New', 'Assigned', 'InAnalysis', 'WaitingOnCustomer', 'SolutionDesign', 'Estimation', 'DemoOrPoc', 'Completed'];
export const PRESALES_LABEL: Readonly<Record<PresalesStatus, string>> = {
  New: 'New', Assigned: 'Assigned', InAnalysis: 'In analysis', WaitingOnCustomer: 'Waiting on customer', SolutionDesign: 'Solution design',
  Estimation: 'Estimation', DemoOrPoc: 'Demo or POC', Completed: 'Completed', Cancelled: 'Cancelled',
};

export const ESTIMATE_TONE: Readonly<Record<EstimateStatus, string>> = { Draft: '', Submitted: 'warn', Approved: 'ok', Rejected: 'bad', Superseded: '' };

export const PROPOSAL_FLOW: readonly ProposalStatus[] = ['Draft', 'InReview', 'Approved', 'Sent', 'Accepted'];
export const PROPOSAL_LABEL: Readonly<Record<ProposalStatus, string>> = {
  Draft: 'Draft', InReview: 'Waiting for approval', Approved: 'Approved', Sent: 'Sent', Accepted: 'Accepted', Declined: 'Declined', Expired: 'Expired',
};
export const PROPOSAL_TONE: Readonly<Record<ProposalStatus, string>> = { Draft: '', InReview: 'warn', Approved: 'info', Sent: 'info', Accepted: 'ok', Declined: 'bad', Expired: 'bad' };

export const HANDOVER_LABEL: Readonly<Record<HandoverStatus, string>> = { Draft: 'Not started', InProgress: 'In progress', Accepted: 'Accepted by delivery' };
export const HANDOVER_TONE: Readonly<Record<HandoverStatus, string>> = { Draft: '', InProgress: 'warn', Accepted: 'ok' };

export const CAMPAIGN_TYPES: readonly CampaignType[] = ['Email', 'Webinar', 'Event', 'ColdCall', 'Advertising', 'Content', 'Partner', 'Other'];
export const CAMPAIGN_TYPE_LABEL: Readonly<Record<CampaignType, string>> = {
  Email: 'Email', ColdCall: 'Cold calling', Event: 'Event', Webinar: 'Webinar', Advertising: 'Advertising', Content: 'Content', Partner: 'Partner', Other: 'Other',
};
export const CAMPAIGN_STATUSES: readonly CampaignStatus[] = ['Planned', 'Active', 'Paused', 'Completed'];
export const CAMPAIGN_TONE: Readonly<Record<CampaignStatus, string>> = { Planned: 'info', Active: 'ok', Paused: 'warn', Completed: '' };

export const STEP_KINDS: readonly SequenceStepKind[] = ['Email', 'Call', 'LinkedIn', 'Task'];

export const TICKET_STATUSES: readonly TicketStatus[] = ['New', 'Open', 'WaitingOnCustomer', 'Resolved', 'Closed'];
export const TICKET_LABEL: Readonly<Record<TicketStatus, string>> = { New: 'New', Open: 'Open', WaitingOnCustomer: 'Waiting on customer', Resolved: 'Resolved', Closed: 'Closed' };

export const RULE_KIND_LABEL: Readonly<Record<ScoringRuleKind, string>> = {
  TitleContains: 'Job title contains',
  CompanySizeAtLeast: 'Company size at least',
  SourceIs: 'Lead source is',
  FreeEmailDomain: 'Free email address',
  InTerritory: 'In one of our territories',
  Signal: 'Rep marks the signal',
};

/** A small coloured label. Tones: ok, warn, bad, info, red, or none. */
@Component({
  selector: 'gggs-crm-chip',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="crm-chip" [class]="'crm-chip crm-chip--' + (tone() || 'plain')">{{ label() }}</span>`,
})
export class CrmChip {
  readonly label = input.required<string>();
  readonly tone = input<string>('');
}

/** Initials in a circle, with the full name on hover. */
@Component({
  selector: 'gggs-crm-avatar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="crm-av" [title]="name() ?? 'Nobody'">{{ letters() }}</span>`,
})
export class CrmAvatar {
  readonly name = input<string | null>(null);
  protected readonly letters = computed(() => initials(this.name()));
}

/** A lead score in a coloured box: red when hot, amber from 40. */
@Component({
  selector: 'gggs-crm-score',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="crm-score" [class.crm-score--hot]="score() >= hot()" [class.crm-score--warm]="score() < hot() && score() >= 40" [title]="score() >= hot() ? 'Hot lead' : 'Score'">{{ score() }}</span>`,
})
export class CrmScore {
  readonly score = input.required<number>();
  readonly hot = input(60);
}

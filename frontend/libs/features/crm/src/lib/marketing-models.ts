import type { AudienceFilter } from './crm-models';

/** Email campaigns, templates, audience people and settings: mirrors of the API's records. */

export type MessageTiming = 'Now' | 'At' | 'Spread';
export type SendState = 'Draft' | 'Scheduled' | 'Sending' | 'Paused' | 'Sent' | 'Stopped';
export type RecipientStatus = 'Waiting' | 'Queued' | 'Sending' | 'Sent' | 'NotSent' | 'Failed' | 'Skipped';

export interface MessageInput {
  readonly audienceId: string | null;
  readonly templateId: string | null;
  readonly subject: string | null;
  readonly previewText: string | null;
  readonly bodyHtml: string | null;
  readonly timing: MessageTiming;
  /** When an "At" send goes, as an ISO instant. */
  readonly sendAt: string | null;
  readonly perDay: number;
  /** "HH:mm". */
  readonly dailyAt: string;
}

export interface RecipientCounts {
  readonly total: number;
  readonly waiting: number;
  readonly sent: number;
  readonly notSent: number;
  readonly failed: number;
  readonly skipped: number;
  readonly opened: number;
  readonly clicked: number;
  readonly unsubscribed: number;
}

export interface FieldGap { readonly field: string; readonly people: number }

export interface SenderView {
  readonly fromName?: string | null;
  readonly fromAddress?: string | null;
  readonly replyTo?: string | null;
  readonly delivers: boolean;
  readonly isPaused: boolean;
}

export interface MessageView {
  readonly campaignId: string;
  readonly name: string;
  readonly state: SendState;
  readonly audienceId?: string | null;
  readonly audienceName?: string | null;
  readonly templateId?: string | null;
  readonly subject?: string | null;
  readonly previewText?: string | null;
  readonly bodyHtml?: string | null;
  readonly timing: MessageTiming;
  readonly sendAt?: string | null;
  readonly perDay: number;
  readonly dailyAt: string;
  readonly missing: readonly string[];
  readonly willGet: number;
  readonly willSkip: number;
  readonly gaps: readonly FieldGap[];
  readonly counts: RecipientCounts;
  readonly sender: SenderView;
  readonly dailyLimit: number;
  readonly startedAt?: string | null;
  readonly finishedAt?: string | null;
  readonly nextBatchAt?: string | null;
}

export interface RecipientRow {
  readonly id: string;
  readonly email: string;
  readonly name?: string | null;
  readonly company?: string | null;
  readonly status: RecipientStatus;
  readonly sentAt?: string | null;
  readonly openedAt?: string | null;
  readonly clickedAt?: string | null;
  readonly opens: number;
  readonly clicks: number;
  readonly unsubscribedAt?: string | null;
  readonly note?: string | null;
}

export interface RecipientPage { readonly items: readonly RecipientRow[]; readonly total: number; readonly page: number; readonly pageSize: number }

export interface TestResult { readonly sent: boolean; readonly message: string }

export interface CampaignSendRow {
  readonly campaignId: string;
  readonly state: SendState;
  readonly audienceName?: string | null;
  readonly timing: MessageTiming;
  readonly sendAt?: string | null;
  readonly perDay: number;
  readonly total: number;
  readonly sent: number;
  readonly opened: number;
  readonly clicked: number;
  readonly startedAt?: string | null;
  readonly finishedAt?: string | null;
}

export interface MarketingSummary { readonly sent30: number; readonly opened30: number; readonly clicked30: number; readonly campaigns: readonly CampaignSendRow[] }

export interface TemplateItem {
  readonly id: string;
  readonly name: string;
  readonly description?: string | null;
  readonly subject: string;
  readonly previewText?: string | null;
  readonly bodyHtml: string;
  readonly usedBy: number;
  readonly updatedAt: string;
}

export interface TemplateInput {
  readonly name: string;
  readonly description: string | null;
  readonly subject: string | null;
  readonly previewText: string | null;
  readonly bodyHtml: string | null;
}

export interface AudienceSummary {
  readonly id: string;
  readonly name: string;
  readonly description?: string | null;
  readonly filter: AudienceFilter;
  readonly people: number;
  readonly canEmail: number;
  readonly added: number;
}

export interface AudiencePersonRow {
  readonly email: string;
  readonly name?: string | null;
  readonly company?: string | null;
  readonly city?: string | null;
  readonly from: string;
  readonly personId?: string | null;
  readonly blocked?: string | null;
}

export interface AudiencePeople { readonly audience: AudienceSummary; readonly people: readonly AudiencePersonRow[]; readonly cut: boolean }

export interface PersonInput { readonly email: string; readonly firstName: string | null; readonly lastName: string | null; readonly company: string | null; readonly city: string | null }

export interface PeopleImportResult { readonly added: number; readonly alreadyThere: number; readonly suppressed: number; readonly invalid: number }

export interface MarketingSettings { readonly footerAddress?: string | null; readonly defaultFooter: string; readonly dailyLimit: number; readonly sender: SenderView }

export interface MarketingSettingsInput { readonly footerAddress: string | null; readonly dailyLimit: number }

export const SEND_STATE_LABEL: Readonly<Record<SendState, string>> = { Draft: 'Draft', Scheduled: 'Scheduled', Sending: 'Sending', Paused: 'Paused', Sent: 'Sent', Stopped: 'Stopped' };
export const SEND_STATE_TONE: Readonly<Record<SendState, string>> = { Draft: '', Scheduled: 'warn', Sending: 'info', Paused: 'warn', Sent: 'ok', Stopped: 'bad' };

/** The merge fields the editor offers, with the words it shows for each. */
export const MERGE_FIELDS: readonly { readonly key: string; readonly label: string }[] = [
  { key: 'FirstName', label: 'First name' },
  { key: 'LastName', label: 'Last name' },
  { key: 'Company', label: 'Company' },
  { key: 'City', label: 'City' },
  { key: 'SenderName', label: 'Sender name' },
];

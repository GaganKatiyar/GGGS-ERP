import { ApiError } from '@gggs/core/http';
import type { HelpdeskApproval, TicketItem, TicketPriority, TicketStatus } from '@gggs/shared/models';
import { TICKET_STATUS_LABELS } from '@gggs/shared/models';

/** Pieces shared by the helpdesk screens: how a desk looks, where a ticket's clock stands, and its progress. */

export const message = (error: unknown, fallback: string): string => (error instanceof ApiError ? error.message : fallback);

export const DESK_COLORS: readonly string[] = ['#2f6fd6', '#7a4fd0', '#1f8a5b', '#c27c0e', '#0f8b8d', '#d4533b', '#6a43c4', '#5b6476'];

/** PrimeIcons names a desk can wear. */
export const DESK_ICONS: readonly string[] = ['desktop', 'users', 'wallet', 'building', 'calendar', 'send', 'shield', 'briefcase', 'car', 'phone', 'book', 'truck', 'heart', 'cog', 'question-circle'];

const DEFAULT_LOOK: Readonly<Record<string, { color: string; icon: string }>> = {
  IT: { color: '#2f6fd6', icon: 'desktop' },
  HR: { color: '#7a4fd0', icon: 'users' },
  PAYROLL: { color: '#1f8a5b', icon: 'wallet' },
  ADMIN: { color: '#c27c0e', icon: 'building' },
  GRIEVANCE: { color: '#6a43c4', icon: 'shield' },
};

/** A desk's colour and icon: its own, else a default by code, else one picked steadily from its code. */
export function deskLook(desk: { readonly code?: string; readonly color?: string | null; readonly icon?: string | null } | null | undefined): { color: string; icon: string } {
  const fallback = DEFAULT_LOOK[desk?.code ?? ''] ?? { color: DESK_COLORS[hash(desk?.code ?? '') % DESK_COLORS.length]!, icon: 'question-circle' };
  return { color: desk?.color || fallback.color, icon: desk?.icon || fallback.icon };
}

export const statusLabel = (status: TicketStatus): string => TICKET_STATUS_LABELS[status] ?? status;

/** The CSS tone of a status pill. */
export const STATUS_TONE: Readonly<Record<TicketStatus, string>> = {
  Open: 'new',
  PendingApproval: 'appr',
  InProgress: 'prog',
  WaitingOnRequester: 'wait',
  Resolved: 'res',
  Closed: 'closed',
  Cancelled: 'closed',
};

export const isOpen = (status: TicketStatus): boolean => status === 'Open' || status === 'InProgress' || status === 'WaitingOnRequester' || status === 'PendingApproval';

export type SlaKind = 'late' | 'risk' | 'ok' | 'paused' | 'done';

export interface SlaState {
  readonly kind: SlaKind;
  readonly label: string;
  /** For sorting: most urgent first. */
  readonly rank: number;
}

/**
 * Where the ticket's clock stands: the reply target until someone answers, then the resolution
 * target. "At risk" is the last quarter of the window, or the last two hours.
 */
export function slaState(ticket: TicketItem, now: Date = new Date()): SlaState {
  if (!isOpen(ticket.status)) {
    return ticket.resolutionBreached ? { kind: 'done', label: 'Target missed', rank: 9 } : { kind: 'done', label: 'Met', rank: 9 };
  }

  if (ticket.status === 'PendingApproval') {
    return { kind: 'paused', label: 'Awaiting approval', rank: 8 };
  }

  if (ticket.pausedAt) {
    return { kind: 'paused', label: 'Paused · waiting', rank: 7 };
  }

  const replying = !ticket.firstRespondedAt;
  const due = new Date(replying ? ticket.responseDueAt : ticket.resolutionDueAt).getTime();
  const left = due - now.getTime();
  const what = replying ? 'reply' : 'fix';
  if (left < 0) {
    return { kind: 'late', label: `Overdue ${duration(-left)}`, rank: left / 3_600_000 };
  }

  const window = Math.max(1, due - new Date(ticket.createdDate).getTime());
  const risky = left < window / 4 || left < 2 * 3_600_000;
  return { kind: risky ? 'risk' : 'ok', label: `${duration(left)} to ${what}`, rank: (risky ? 1000 : 2000) + left / 3_600_000 };
}

/** "2d 4h", "2h 50m", "40m". */
export function duration(ms: number): string {
  const minutes = Math.max(0, Math.round(ms / 60_000));
  const days = Math.floor(minutes / 1440);
  const hours = Math.floor((minutes % 1440) / 60);
  const mins = minutes % 60;
  if (days > 0) {
    return hours ? `${days}d ${hours}h` : `${days}d`;
  }

  if (hours > 0) {
    return mins ? `${hours}h ${mins}m` : `${hours}h`;
  }

  return `${mins}m`;
}

/** How far through the window a target is, 0 to 100, for the progress bars. */
export function elapsedPercent(from: string, due: string, until: Date | string | null | undefined = new Date()): number {
  const start = new Date(from).getTime();
  const end = new Date(due).getTime();
  const at = until ? new Date(until).getTime() : Date.now();
  return Math.max(0, Math.min(100, Math.round(((at - start) / Math.max(1, end - start)) * 100)));
}

/** How priority scales a desk's targets, as the server does. */
export const PRIORITY_FACTOR: Readonly<Record<TicketPriority, number>> = { Urgent: 0.25, High: 0.5, Medium: 1, Low: 2 };

export const targetHours = (hours: number, priority: TicketPriority): number => Math.max(1, Math.round(hours * PRIORITY_FACTOR[priority] * 10) / 10);

/** "4 hours", "1 day", "2.5 days". */
export function hoursText(hours: number): string {
  if (hours >= 24 && hours % 12 === 0) {
    const days = hours / 24;
    return `${days} day${days === 1 ? '' : 's'}`;
  }

  return `${hours} hour${hours === 1 ? '' : 's'}`;
}

export const APPROVER_TEXT: Readonly<Record<HelpdeskApproval, string>> = {
  None: 'No approval needed',
  ReportingManager: 'Reporting manager',
  ProjectManager: 'Project manager',
  DeskOwner: 'Desk owner',
};

export interface Step {
  readonly label: string;
  readonly state: 'done' | 'now' | 'todo' | 'stop';
}

/** The ticket's journey: raised, approved (when the type asks), in progress, resolved, closed. */
export function ticketSteps(ticket: Pick<TicketItem, 'status' | 'approval'>): readonly Step[] {
  const labels = ['Raised', ...(ticket.approval && ticket.approval !== 'NotNeeded' ? ['Approved'] : []), 'In progress', 'Resolved', 'Closed'];
  const at: Record<TicketStatus, string> = {
    PendingApproval: 'Approved',
    Open: 'In progress',
    InProgress: 'In progress',
    WaitingOnRequester: 'In progress',
    Resolved: 'Resolved',
    Closed: 'Closed',
    Cancelled: 'Closed',
  };
  const current = labels.indexOf(at[ticket.status]);
  return labels.map((label, index) => {
    if (ticket.status === 'Cancelled') {
      return index < current ? { label, state: index === 0 ? 'done' : 'todo' } : { label: index === current ? 'Cancelled' : label, state: index === current ? 'stop' : 'todo' };
    }

    if (ticket.status === 'Closed') {
      return { label, state: 'done' };
    }

    return { label, state: index < current ? 'done' : index === current ? 'now' : 'todo' };
  });
}

const AVATAR_COLORS = ['#2f6fd6', '#7a4fd0', '#1f8a5b', '#c27c0e', '#0f8b8d', '#d4533b', '#6a43c4'];

export const avatarColor = (name: string | null | undefined): string => AVATAR_COLORS[hash(name ?? '') % AVATAR_COLORS.length]!;

export const initials = (name: string | null | undefined): string =>
  (name ?? '?')
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0]!.toUpperCase())
    .join('') || '?';

export const fileSize = (bytes: number): string => (bytes >= 1_048_576 ? `${(bytes / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`);

/** What the server takes as an attachment: PDF, JPEG or PNG up to 5 MB. */
export const ATTACHMENT_TYPES = '.pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg';

export const MAX_ATTACHMENT_BYTES = 5 * 1024 * 1024;

export function attachmentProblem(file: File): string | null {
  if (file.size > MAX_ATTACHMENT_BYTES) {
    return `${file.name} is larger than 5 MB.`;
  }

  return /\.(pdf|png|jpe?g)$/i.test(file.name) ? null : `${file.name}: attach a PDF, JPEG or PNG file.`;
}

/** Opens a file fetched as a blob in a new tab, or saves it when the browser will not show it. */
export function openBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.target = '_blank';
  link.rel = 'noopener';
  if (!/^(image\/|application\/pdf)/.test(blob.type)) {
    link.download = fileName;
  }

  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

function hash(text: string): number {
  return [...text].reduce((sum, char) => (sum * 31 + char.charCodeAt(0)) >>> 0, 7);
}

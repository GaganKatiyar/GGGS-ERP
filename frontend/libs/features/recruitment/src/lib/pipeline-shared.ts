import type { ApplicationStage, DropKind, JobApplicationItem } from '@gggs/shared/models';
import { localIsoDate } from '@gggs/shared/ui';

/** Stage colours, shared by the board columns, the cards' stage bars and the list. */
export const STAGE_COLORS: Readonly<Record<string, string>> = {
  Applied: '#7c8796',
  Screening: '#1e6fb8',
  Shortlisted: '#6b4fd1',
  Interview: '#d81324',
  Offer: '#c27a00',
  Hired: '#0e6b30',
};

export const today = () => localIsoDate(new Date());
export const dayDiff = (from: string, to: string) => Math.round((Date.parse(to) - Date.parse(from)) / 86_400_000);

/** How urgent a next step is: late (due before today), soon (within two days) or on track. */
export function dueState(due: string | undefined, on = today()): 'late' | 'soon' | '' {
  if (!due) {
    return '';
  }
  const days = dayDiff(on, due);
  return days < 0 ? 'late' : days <= 2 ? 'soon' : '';
}

/** "3 days late", "due today", "due tomorrow", or the date. */
export function dueLabel(due: string, on = today()): string {
  const days = dayDiff(on, due);
  if (days < 0) {
    return `${-days} day${days === -1 ? '' : 's'} late`;
  }
  if (days === 0) {
    return 'due today';
  }
  if (days === 1) {
    return 'due tomorrow';
  }
  return `due ${new Date(due + 'T00:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}`;
}

const AVATAR_COLORS = ['#d81324', '#1e6fb8', '#6b4fd1', '#0e6b30', '#c27a00', '#0f766e', '#9d174d'];
export const avatarColor = (name: string) => AVATAR_COLORS[[...name].reduce((sum, c) => sum + c.charCodeAt(0), 0) % AVATAR_COLORS.length];
export const initials = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');
export const scoreClass = (score: number) => (score >= 80 ? 'pl__score--high' : score >= 60 ? 'pl__score--mid' : 'pl__score--low');
export const lakh = (amount: number | undefined) => (amount === undefined ? '' : `₹${(amount / 100_000).toLocaleString('en-IN', { maximumFractionDigits: 1 })} L`);

/** Late next steps first (most overdue first), then best match: the order of a stage's cards. */
export function byNeedsAction(a: JobApplicationItem, b: JobApplicationItem, on = today()): number {
  const lateA = dueState(a.nextStepDue, on) === 'late';
  const lateB = dueState(b.nextStepDue, on) === 'late';
  if (lateA !== lateB) {
    return lateA ? -1 : 1;
  }
  if (lateA && lateB) {
    return (a.nextStepDue ?? '').localeCompare(b.nextStepDue ?? '');
  }
  return b.matchScore - a.matchScore;
}

export const isDropped = (a: JobApplicationItem) => a.stage === 'Rejected' || a.stage === 'Withdrawn';

/** How it left; rows from before drop kinds were recorded fall back on the stage. */
export const dropKindOf = (a: JobApplicationItem): DropKind => a.dropKind ?? (a.stage === 'Withdrawn' ? 'BackedOut' : 'RejectedByUs');

/** Where Reopen puts a dropped application back: the stage it left at, or Interview when that was Offer. */
export const reopensAt = (a: JobApplicationItem): ApplicationStage => (a.leftAt === 'Offer' ? 'Interview' : (a.leftAt ?? 'Applied'));

/** Drop-offs counted by the stage they left at and by reason, most common reason first. */
export function dropStats(
  dropped: readonly JobApplicationItem[],
  stages: readonly ApplicationStage[],
  reasonLabel: (code: string | undefined) => string,
): {
  byStage: readonly { stage: ApplicationStage; count: number }[];
  byReason: readonly { reason: string; count: number }[];
} {
  const byStage = stages.map((stage) => ({
    stage,
    count: dropped.filter((a) => (a.leftAt ?? 'Applied') === stage).length,
  }));
  const reasons = new Map<string, number>();
  for (const a of dropped) {
    const reason = a.dropReason ? reasonLabel(a.dropReason) : 'No reason chosen';
    reasons.set(reason, (reasons.get(reason) ?? 0) + 1);
  }
  const byReason = [...reasons].map(([reason, count]) => ({ reason, count })).sort((x, y) => y.count - x.count || x.reason.localeCompare(y.reason));
  return { byStage, byReason };
}

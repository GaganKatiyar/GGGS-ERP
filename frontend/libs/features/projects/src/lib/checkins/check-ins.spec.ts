import type { PerformanceRow, ProjectCheckInItem } from '@gggs/shared/models';
import { describe, expect, it } from 'vitest';
import { bar, itemKey, matchesReview, missedCount, periodLabel, reviewCounts, signalText, statusLabel, timeText } from './check-ins';

const item = (changes: Partial<ProjectCheckInItem>): ProjectCheckInItem => ({
  id: 'c1',
  projectId: 'p1',
  projectCode: 'NWCOM',
  projectName: 'Commerce rebuild',
  employeeId: 'e1',
  employeeName: 'Sara Thomas',
  cadence: 'Daily',
  periodStart: '2026-11-27',
  periodEnd: '2026-11-27',
  status: 'Submitted',
  late: false,
  needsHelp: false,
  ratingRequired: true,
  canReview: true,
  ...changes,
});

describe('check-ins', () => {
  it('labels days and weeks', () => {
    expect(periodLabel('Daily', '2026-11-27')).toBe('Fri 27 Nov');
    expect(periodLabel('Weekly', '2026-11-23')).toBe('Week of 23 Nov');
    expect(timeText('18:00:00')).toBe('6:00 PM');
    expect(timeText('09:30:00')).toBe('9:30 AM');
  });

  it('filters the review list by status, project and person', () => {
    const items = [
      item({ id: 'a', needsHelp: true }),
      item({ id: 'b', blockers: 'Waiting on data', projectId: 'p2' }),
      item({ id: null, status: 'Missed', employeeName: 'Rohan Das' }),
      item({ id: 'd', status: 'Reviewed', rating: 4 }),
    ];
    expect(items.filter((row) => matchesReview(row, 'pending', '', '')).map((row) => row.id)).toEqual(['a', 'b']);
    expect(items.filter((row) => matchesReview(row, 'blockers', 'p2', '')).map((row) => row.id)).toEqual(['b']);
    expect(items.filter((row) => matchesReview(row, 'all', '', 'rohan')).map((row) => row.status)).toEqual(['Missed']);
    expect(reviewCounts(items)).toEqual({ pending: 2, blockers: 2, missed: 1, reviewed: 1 });
    expect(statusLabel(items[3])).toBe('Rated 4/5');
    expect(itemKey(items[2])).toBe('missed:p1:e1:2026-11-27');
    expect(missedCount([...items, item({ id: null, status: 'Missed', periodStart: '2026-11-26' })], items[2])).toBe(2);
  });

  it('explains signals and sizes bars', () => {
    const row = { mood: 4.8, rating: 3, onTime: 4, expected: 6, workload: 'TooMuch' } as PerformanceRow;
    expect(signalText(row, 'PerceptionGap')).toContain('4.8');
    expect(signalText(row, 'IrregularCheckIns')).toBe('4 of 6 check-ins on time, so problems surface late.');
    expect(bar(5, 60)).toBe(60);
    expect(bar(null, 60)).toBe(0);
  });
});

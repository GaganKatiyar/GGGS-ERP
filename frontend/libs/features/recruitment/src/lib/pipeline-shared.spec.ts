import type { JobApplicationItem } from '@gggs/shared/models';
import { PIPELINE_STAGES, dropReasonLabel } from '@gggs/shared/models';
import { byNeedsAction, dropKindOf, dropStats, reopensAt } from './pipeline-shared';

const row = (change: Partial<JobApplicationItem>): JobApplicationItem =>
  ({
    id: change.candidateName ?? 'x',
    candidateName: 'x',
    stage: 'Applied',
    matchScore: 50,
    ...change,
  }) as JobApplicationItem;

describe('pipeline helpers', () => {
  it('puts late next steps first, the most overdue first, then the best match', () => {
    const on = '2026-11-19';
    const rows = [
      row({ candidateName: 'strong', matchScore: 95 }),
      row({
        candidateName: 'late2',
        matchScore: 40,
        nextStepDue: '2026-11-17',
      }),
      row({
        candidateName: 'late5',
        matchScore: 60,
        nextStepDue: '2026-11-14',
      }),
      row({ candidateName: 'soon', matchScore: 70, nextStepDue: '2026-11-20' }),
    ];

    expect([...rows].sort((a, b) => byNeedsAction(a, b, on)).map((a) => a.candidateName)).toEqual(['late5', 'late2', 'strong', 'soon']);
  });

  it('falls back on the stage for rows dropped before drop kinds were kept', () => {
    expect(dropKindOf(row({ stage: 'Withdrawn' }))).toBe('BackedOut');
    expect(dropKindOf(row({ stage: 'Rejected' }))).toBe('RejectedByUs');
    expect(dropKindOf(row({ stage: 'Withdrawn', dropKind: 'NoShow' }))).toBe('NoShow');
  });

  it('reopens at the stage left, except an offer, which goes back to interview', () => {
    expect(reopensAt(row({ stage: 'Rejected', leftAt: 'Shortlisted' }))).toBe('Shortlisted');
    expect(reopensAt(row({ stage: 'Withdrawn', leftAt: 'Offer' }))).toBe('Interview');
    expect(reopensAt(row({ stage: 'Rejected' }))).toBe('Applied');
  });

  it('counts drop-offs by the stage left at and by reason, most common first', () => {
    const stats = dropStats(
      [
        row({ stage: 'Rejected', leftAt: 'Screening', dropReason: 'Salary' }),
        row({
          stage: 'Withdrawn',
          leftAt: 'Interview',
          dropReason: 'OtherOffer',
        }),
        row({ stage: 'Rejected', leftAt: 'Screening', dropReason: 'Salary' }),
        row({ stage: 'Withdrawn', leftAt: 'Offer' }),
      ],
      PIPELINE_STAGES,
      dropReasonLabel,
    );

    expect(stats.byStage.map((s) => s.count)).toEqual([0, 2, 0, 1, 1]);
    expect(stats.byReason).toEqual([
      { reason: 'Salary expectation', count: 2 },
      { reason: 'No reason chosen', count: 1 },
      { reason: 'Took another offer', count: 1 },
    ]);
  });
});

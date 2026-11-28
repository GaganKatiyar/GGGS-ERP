import { describe, expect, it } from 'vitest';
import type { TicketItem } from '@gggs/shared/models';
import { deskLook, duration, elapsedPercent, hoursText, initials, slaState, targetHours, ticketSteps } from './helpdesk-shared';

const now = new Date('2026-11-19T12:00:00Z');

function ticket(change: Partial<TicketItem>): TicketItem {
  return {
    id: 't',
    number: 'TKT-000001',
    requesterEmployeeId: 'r',
    categoryId: 'c',
    categoryName: 'IT support',
    subject: 'VPN',
    priority: 'Medium',
    status: 'InProgress',
    isConfidential: false,
    createdDate: '2026-11-19T04:00:00Z',
    responseDueAt: '2026-11-19T08:00:00Z',
    resolutionDueAt: '2026-11-20T04:00:00Z',
    firstRespondedAt: '2026-11-19T05:00:00Z',
    responseBreached: false,
    resolutionBreached: false,
    ...change,
  };
}

describe('slaState', () => {
  it('counts down to the reply until someone answers, then to the fix', () => {
    expect(slaState(ticket({ firstRespondedAt: undefined, responseDueAt: '2026-11-19T15:00:00Z' }), now)).toMatchObject({ kind: 'ok', label: '3h to reply' });
    expect(slaState(ticket({}), now)).toMatchObject({ kind: 'ok', label: '16h to fix' });
  });

  it('warns in the last stretch and says how late an overdue ticket is', () => {
    expect(slaState(ticket({ resolutionDueAt: '2026-11-19T13:30:00Z' }), now)).toMatchObject({ kind: 'risk', label: '1h 30m to fix' });
    expect(slaState(ticket({ resolutionDueAt: '2026-11-19T09:00:00Z' }), now)).toMatchObject({ kind: 'late', label: 'Overdue 3h' });
  });

  it('shows a stopped clock while waiting, and the outcome once done', () => {
    expect(slaState(ticket({ status: 'PendingApproval' }), now).kind).toBe('paused');
    expect(slaState(ticket({ status: 'WaitingOnRequester', pausedAt: '2026-11-19T10:00:00Z' }), now).label).toBe('Paused · waiting');
    expect(slaState(ticket({ status: 'Resolved', resolutionBreached: true }), now)).toMatchObject({ kind: 'done', label: 'Target missed' });
  });

  it('ranks overdue before at risk before on track', () => {
    const late = slaState(ticket({ resolutionDueAt: '2026-11-19T09:00:00Z' }), now).rank;
    const risk = slaState(ticket({ resolutionDueAt: '2026-11-19T13:00:00Z' }), now).rank;
    const ok = slaState(ticket({}), now).rank;
    expect(late).toBeLessThan(risk);
    expect(risk).toBeLessThan(ok);
  });
});

describe('ticketSteps', () => {
  it('adds the approval step only when the request type asks for one', () => {
    expect(ticketSteps({ status: 'InProgress', approval: 'NotNeeded' }).map((step) => step.label)).toEqual(['Raised', 'In progress', 'Resolved', 'Closed']);
    expect(ticketSteps({ status: 'PendingApproval', approval: 'Pending' }).map((step) => step.state)).toEqual(['done', 'now', 'todo', 'todo', 'todo']);
  });

  it('marks a cancelled ticket where it stopped', () => {
    expect(ticketSteps({ status: 'Cancelled', approval: 'Rejected' }).at(-1)).toEqual({ label: 'Cancelled', state: 'stop' });
    expect(ticketSteps({ status: 'Closed', approval: 'NotNeeded' }).every((step) => step.state === 'done')).toBe(true);
  });
});

describe('helpers', () => {
  it('formats durations, targets and names', () => {
    expect(duration(26 * 3_600_000)).toBe('1d 2h');
    expect(duration(40 * 60_000)).toBe('40m');
    expect(targetHours(24, 'Urgent')).toBe(6);
    expect(targetHours(1, 'Urgent')).toBe(1);
    expect(hoursText(48)).toBe('2 days');
    expect(hoursText(4)).toBe('4 hours');
    expect(initials('ritika menon')).toBe('RM');
    expect(elapsedPercent('2026-11-19T00:00:00Z', '2026-11-19T10:00:00Z', '2026-11-19T05:00:00Z')).toBe(50);
  });

  it('gives each desk a steady colour and icon', () => {
    expect(deskLook({ code: 'IT' })).toEqual({ color: '#2f6fd6', icon: 'desktop' });
    expect(deskLook({ code: 'IT', color: '#123456', icon: 'car' })).toEqual({ color: '#123456', icon: 'car' });
    expect(deskLook({ code: 'NEW' })).toEqual(deskLook({ code: 'NEW' }));
  });
});

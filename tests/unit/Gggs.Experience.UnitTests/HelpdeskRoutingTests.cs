using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Helpdesk.Domain;
using Shouldly;

namespace Gggs.Experience.UnitTests;

/// <summary>Request types, teams, approvals and the paused clock.</summary>
public sealed class HelpdeskRoutingTests
{
    private static readonly DateTime Raised = new(2026, 11, 19, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Requester = Guid.NewGuid();
    private static readonly HelpdeskCategory It = HelpdeskCategory.Create("IT", "IT support", null, null, 4, 24, false);

    private static Ticket Raise(TicketRouting? routing = null)
        => Ticket.Raise("TKT-000001", Requester, It, "Repo access", "Need write access", TicketPriority.Medium, Raised, routing);

    [Fact]
    public void Round_robin_hands_tickets_to_each_member_in_turn_and_least_busy_to_the_lightest()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        var team = HelpdeskTeam.Create("Desktop support", null, TeamAssignment.RoundRobin, [a, b, c]);
        Dictionary<Guid, int> load = new() { [a] = 5, [b] = 1, [c] = 3 };
        new[] { team.PickAssignee(load), team.PickAssignee(load), team.PickAssignee(load), team.PickAssignee(load) }.ShouldBe([a, b, c, a]);

        team.Update("Desktop support", null, TeamAssignment.LeastBusy, [a, b, c], active: true);
        team.PickAssignee(load).ShouldBe(b);

        team.Update("Desktop support", null, TeamAssignment.Manual, [a, b, c], active: true);
        team.PickAssignee(load).ShouldBeNull();
    }

    [Fact]
    public void A_member_who_leaves_the_team_does_not_break_the_round()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var team = HelpdeskTeam.Create("DevOps", null, TeamAssignment.RoundRobin, [a, b]);
        team.PickAssignee(new Dictionary<Guid, int>()).ShouldBe(a);
        team.Update("DevOps", null, TeamAssignment.RoundRobin, [b], active: true);
        team.LastAssignedEmployeeId.ShouldBeNull();
        team.PickAssignee(new Dictionary<Guid, int>()).ShouldBe(b);
        team.Includes(b).ShouldBeTrue();
        team.Includes(a).ShouldBeFalse();
    }

    [Fact]
    public void A_request_type_checks_its_extra_fields_and_keeps_the_answers_in_order()
    {
        var type = HelpdeskRequestType.Create(It.Id, "Repository access", null, null, HelpdeskApproval.ProjectManager, null, null,
            [new("Repository", "Text", true), new("Access level", "Choice", true, ["Read", "Write"]), new("Needed until", "Date", false)], 1);

        Should.Throw<DomainRuleException>(() => type.Answer(new Dictionary<string, string?> { ["Access level"] = "Write" })).ErrorCode.ShouldBe("TICKET_FIELD");
        Should.Throw<DomainRuleException>(() => type.Answer(new Dictionary<string, string?> { ["Repository"] = "pms", ["Access level"] = "Owner" })).ErrorCode.ShouldBe("TICKET_FIELD");
        Should.Throw<DomainRuleException>(() => type.Answer(new Dictionary<string, string?> { ["Repository"] = "pms", ["Access level"] = "Read", ["Needed until"] = "31/03/2027" })).ErrorCode.ShouldBe("TICKET_FIELD");

        type.Answer(new Dictionary<string, string?> { ["Access level"] = "Write", ["Repository"] = " pms " })
            .ShouldBe([new TicketFieldValue("Repository", "pms"), new TicketFieldValue("Access level", "Write")]);
    }

    [Fact]
    public void A_request_type_needs_sensible_fields_and_both_targets_or_neither()
    {
        Should.Throw<DomainRuleException>(() => HelpdeskRequestType.Create(It.Id, "Bad", null, null, HelpdeskApproval.None, null, null, [new("Pick", "Choice", true, ["Only one"])], 1))
            .ErrorCode.ShouldBe("HELPDESK_FIELD_OPTIONS");
        Should.Throw<DomainRuleException>(() => HelpdeskRequestType.Create(It.Id, "Bad", null, null, HelpdeskApproval.None, null, null, [new("A", "Text", true), new("a", "Text", false)], 1))
            .ErrorCode.ShouldBe("HELPDESK_FIELD_LABEL");
        Should.Throw<DomainRuleException>(() => HelpdeskRequestType.Create(It.Id, "Bad", null, null, HelpdeskApproval.None, 2, null, [], 1))
            .ErrorCode.ShouldBe("HELPDESK_SLA");

        HelpdeskRequestType.Create(It.Id, "Fast", null, null, HelpdeskApproval.None, 1, 4, [], 1).Targets(It).ShouldBe((1, 4));
        HelpdeskRequestType.Create(It.Id, "Desk's", null, null, HelpdeskApproval.None, null, null, [], 1).Targets(It).ShouldBe((4, 24));
    }

    [Fact]
    public void A_ticket_waiting_for_approval_holds_its_clock_until_approved()
    {
        Guid manager = Guid.NewGuid();
        Ticket ticket = Raise(new TicketRouting { AssigneeEmployeeId = Guid.NewGuid(), ApproverEmployeeId = manager, ResponseHours = 4, ResolutionHours = 24 });
        ticket.Status.ShouldBe(TicketStatus.PendingApproval);
        ticket.Approval.ShouldBe(TicketApproval.Pending);
        ticket.AssigneeEmployeeId.ShouldBeNull();
        ticket.IsOpen.ShouldBeTrue();

        ticket.CheckSla(Raised.AddHours(30)).ShouldBe((false, false));
        Should.Throw<DomainRuleException>(() => ticket.MoveTo(TicketStatus.InProgress, null, Raised.AddHours(1))).ErrorCode.ShouldBe("TICKET_AWAITING_APPROVAL");

        ticket.Approve("OK for the sprint", Raised.AddHours(10));
        ticket.Status.ShouldBe(TicketStatus.Open);
        ticket.ResponseDueAt.ShouldBe(Raised.AddHours(14));
        ticket.ResolutionDueAt.ShouldBe(Raised.AddHours(34));
        Should.Throw<DomainRuleException>(() => ticket.Approve(null, Raised.AddHours(11))).ErrorCode.ShouldBe("TICKET_APPROVAL");
    }

    [Fact]
    public void Declining_needs_a_reason_and_cancels_the_ticket()
    {
        Ticket ticket = Raise(new TicketRouting { ApproverEmployeeId = Guid.NewGuid() });
        Should.Throw<DomainRuleException>(() => ticket.Reject(" ", Raised.AddHours(1))).ErrorCode.ShouldBe("TICKET_APPROVAL_NOTE");
        ticket.Reject("Use the shared account instead", Raised.AddHours(1));
        ticket.Status.ShouldBe(TicketStatus.Cancelled);
        ticket.Approval.ShouldBe(TicketApproval.Rejected);
        ticket.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void Waiting_on_the_requester_pauses_the_clock_and_their_reply_restarts_it()
    {
        Ticket ticket = Raise();
        ticket.MoveTo(TicketStatus.WaitingOnRequester, null, Raised.AddHours(1));
        ticket.PausedAt.ShouldBe(Raised.AddHours(1));
        ticket.CheckSla(Raised.AddHours(40)).ShouldBe((false, false));

        ticket.RequesterReplied(Raised.AddHours(10));
        ticket.Status.ShouldBe(TicketStatus.InProgress);
        ticket.PausedAt.ShouldBeNull();
        ticket.PausedMinutes.ShouldBe(9 * 60);
        ticket.ResolutionDueAt.ShouldBe(Raised.AddHours(33));
        ticket.CheckSla(Raised.AddHours(32)).ShouldBe((false, false));
        ticket.CheckSla(Raised.AddHours(34)).ShouldBe((false, true));
    }

    [Fact]
    public void A_ticket_carries_its_routing_answers_and_people_copied_in()
    {
        Guid team = Guid.NewGuid(), agent = Guid.NewGuid(), boss = Guid.NewGuid();
        Ticket ticket = Raise(new TicketRouting
        {
            TeamId = team,
            AssigneeEmployeeId = agent,
            ResponseHours = 2,
            ResolutionHours = 8,
            RaisedByEmployeeId = boss,
            Fields = [new TicketFieldValue("Repository", "pms")],
            Cc = [boss, Requester, boss],
        });
        ticket.TeamId.ShouldBe(team);
        ticket.AssigneeEmployeeId.ShouldBe(agent);
        ticket.RaisedByEmployeeId.ShouldBe(boss);
        ticket.ResolutionDueAt.ShouldBe(Raised.AddHours(8));
        ticket.FieldValues.ShouldBe([new TicketFieldValue("Repository", "pms")]);
        ticket.CcEmployeeIds.ShouldBe([boss]);

        Should.Throw<DomainRuleException>(() => ticket.SetCc(Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()))).ErrorCode.ShouldBe("TICKET_CC");
    }
}

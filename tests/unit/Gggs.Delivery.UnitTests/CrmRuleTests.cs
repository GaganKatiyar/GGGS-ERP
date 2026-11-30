using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Crm.Application;
using Gggs.Modules.Crm.Domain;
using Shouldly;

namespace Gggs.Delivery.UnitTests;

public sealed class CrmRuleTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 11, 29);

    private static CrmLead Lead(string? title = "Head of Digital", string? email = "priya@orbital.example", string? source = "Webinar")
        => CrmLead.Create(new LeadDetails("Priya Nair", title, email, null, null, "Orbital Retail", source, null, null), Guid.NewGuid());

    [Theory]
    [InlineData("https://www.Kestrel-Fin.example/about?x=1", "kestrel-fin.example")]
    [InlineData("rahul@kestrelfin.example", "kestrelfin.example")]
    [InlineData("kestrelfin.example:8080", "kestrelfin.example")]
    [InlineData("not a site", null)]
    public void A_website_or_email_is_reduced_to_its_domain(string input, string? expected)
        => CrmText.Domain(input).ShouldBe(expected);

    [Fact]
    public void Company_names_match_without_their_legal_suffixes()
    {
        CrmText.NameKey("Sunrise Traders Pvt. Ltd.").ShouldBe(CrmText.NameKey("Sunrise Traders"));
        CrmText.NameKey("The Atlas Infra Limited").ShouldBe("atlasinfra");
        CrmText.NameKey("Tandem & Co").ShouldBe("tandem");
        CrmText.IsFreeMail("someone@gmail.com").ShouldBeTrue();
        CrmText.IsFreeMail("someone@kestrelfin.example").ShouldBeFalse();
    }

    [Fact]
    public void The_financial_year_sets_the_quarters()
    {
        CrmSettings settings = CrmSettings.Default();
        settings.QuarterOf(new DateOnly(2026, 11, 29)).ShouldBe((2026, 3));
        settings.QuarterOf(new DateOnly(2027, 2, 1)).ShouldBe((2026, 4));
        settings.QuarterOf(new DateOnly(2026, 4, 1)).ShouldBe((2026, 1));
        settings.QuarterRange(2026, 3).ShouldBe((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31)));
        settings.Update(60, 10, "inr", 1);
        settings.Currency.ShouldBe("INR");
        settings.QuarterOf(new DateOnly(2026, 11, 29)).ShouldBe((2026, 4));
    }

    [Fact]
    public void A_lead_scores_the_rules_it_matches_between_0_and_100()
    {
        List<CrmScoringRule> rules = [.. CrmDefaults.Rules()];
        CrmLead lead = Lead();
        lead.SetSignals(["Pricing", "pricing", "emails"]);
        lead.Signals.ShouldBe(["pricing", "emails"]);
        CrmCompany company = CrmCompany.Create(new CompanyDetails("Orbital Retail", "orbital.example", "Retail", "Delhi", "India", 5400, null, null, null, null, null), LifecycleStage.Lead, null);
        company.PlaceIn(Guid.NewGuid());

        (int score, List<ScoreLine> lines) = CrmAccess.Score(lead, company, rules);
        lines.Select(line => line.Points).ShouldBe([20, 15, 10, 10, 15, 10]);
        score.ShouldBe(80);

        // A free mail address costs points, and the score never goes below zero.
        (int cold, _) = CrmAccess.Score(Lead(title: "Intern", email: "someone@gmail.com", source: "Website"), null, rules);
        cold.ShouldBe(0);
    }

    [Fact]
    public void A_lead_is_closed_once_converted_or_disqualified()
    {
        CrmLead lead = Lead();
        Should.Throw<DomainRuleException>(() => lead.SetStatus(LeadStatus.Converted)).ErrorCode.ShouldBe("CRM_LEAD_STATUS");
        lead.SetStatus(LeadStatus.Interested);
        lead.Convert(Guid.NewGuid());
        lead.Status.ShouldBe(LeadStatus.Converted);
        Should.Throw<DomainRuleException>(() => lead.Disqualify("No budget")).ErrorCode.ShouldBe("CRM_LEAD_CLOSED");
    }

    [Fact]
    public void A_deal_is_won_or_lost_only_through_those_stages_and_stays_won_once_booked()
    {
        CrmStage open = CrmStage.Create("Discovery", 10, "#64748b", 1, StageKind.Open);
        CrmStage won = CrmStage.Create("Won", 30, "#16a34a", 1, StageKind.Won);
        CrmStage lost = CrmStage.Create("Lost", 0, "#dc2626", 1, StageKind.Lost);
        won.Probability.ShouldBe(100);
        open.Colour.ShouldBe("#64748B");

        CrmDeal deal = CrmDeal.Create(new DealDetails("Portal", Guid.NewGuid(), null, 4_200_000m, "inr", Today.AddDays(30), null, null, null, null, null), open.Id, Guid.NewGuid(), null, Now);
        Should.Throw<DomainRuleException>(() => deal.MoveTo(won, Now)).ErrorCode.ShouldBe("CRM_DEAL_CLOSE");

        Guid competitor = Guid.NewGuid();
        deal.Lose(lost, "Price", competitor, Today, Now);
        deal.ClosedOn.ShouldBe(Today);
        deal.CompetitorIds.ShouldBe([competitor]);

        deal.MoveTo(open, Now);
        deal.ClosedOn.ShouldBeNull();
        deal.LostReason.ShouldBeNull();

        deal.Win(won, Today, Now);
        deal.RecordBooking(Guid.NewGuid(), "2026-27/Q3/POR_01");
        Should.Throw<DomainRuleException>(() => deal.MoveTo(open, Now)).ErrorCode.ShouldBe("CRM_DEAL_BOOKED");
        Should.Throw<DomainRuleException>(() => deal.Lose(lost, "Price", null, Today, Now)).ErrorCode.ShouldBe("CRM_DEAL_BOOKED");
    }

    [Fact]
    public void An_estimate_prices_cost_with_contingency_then_margin_and_locks_once_submitted()
    {
        var estimate = CrmEstimate.Create(Guid.NewGuid(), 1, [new EstimateLine("Architect", 80, 3200), new EstimateLine("Developer", 640, 1600)], 10, 25, null);
        estimate.Cost.ShouldBe(1_280_000m);
        estimate.Price.ShouldBe(1_760_000m);
        estimate.Submit();
        Should.Throw<DomainRuleException>(() => estimate.Update([new EstimateLine("Developer", 1, 1)], 0, 0, null)).ErrorCode.ShouldBe("CRM_ESTIMATE_LOCKED");
        estimate.Decide(approved: false);
        estimate.Status.ShouldBe(EstimateStatus.Rejected);
        estimate.Update([new EstimateLine("Developer", 10, 1000)], 0, 0, null);
        estimate.Status.ShouldBe(EstimateStatus.Draft);
        Should.Throw<DomainRuleException>(() => CrmEstimate.Create(Guid.NewGuid(), 1, [new EstimateLine(" ", 1, 1)], 0, 0, null)).ErrorCode.ShouldBe("CRM_ESTIMATE_LINES");
    }

    [Fact]
    public void A_proposal_above_the_discount_limit_waits_for_approval_and_goes_back_to_draft_if_refused()
    {
        var proposal = CrmProposal.Create(Guid.NewGuid(), 1, new ProposalDetails("Portal", null, 4_000_000m, "INR", 12, Today.AddDays(30), "Scope", null));
        proposal.NetAmount.ShouldBe(3_520_000m);
        Should.Throw<DomainRuleException>(() => proposal.MarkSent(Today)).ErrorCode.ShouldBe("CRM_PROPOSAL_SEND");

        proposal.Submit(needsApproval: true);
        proposal.Status.ShouldBe(ProposalStatus.InReview);
        proposal.Decide(approved: false);
        proposal.Status.ShouldBe(ProposalStatus.Draft);

        proposal.Submit(needsApproval: false);
        proposal.Status.ShouldBe(ProposalStatus.Approved);
        proposal.MarkSent(Today);
        proposal.Answer(accepted: true);
        proposal.Status.ShouldBe(ProposalStatus.Accepted);
    }

    [Fact]
    public void A_handover_is_accepted_only_with_every_item_ticked()
    {
        var handover = CrmHandover.Start(Guid.NewGuid());
        handover.Items.Count.ShouldBe(CrmHandover.DefaultItems.Count);
        handover.MarkBookingApproved();
        handover.Items.Count(item => item.Done).ShouldBe(1);
        handover.Status.ShouldBe(HandoverStatus.InProgress);
        Should.Throw<DomainRuleException>(() => handover.Accept(null, Now)).ErrorCode.ShouldBe("CRM_HANDOVER_OPEN");
        handover.Update([.. handover.Items.Select(item => item with { Done = true })], Today, "Kick-off on site");
        handover.Accept(null, Now);
        handover.Status.ShouldBe(HandoverStatus.Accepted);
    }

    [Fact]
    public void A_sequence_hands_out_the_steps_that_are_due_and_finishes_after_the_last()
    {
        SequenceStep[] steps = [new(0, SequenceStepKind.Email, "Intro"), new(3, SequenceStepKind.Call, "Call"), new(7, SequenceStepKind.Email, "Follow up")];
        var enrollment = CrmSequenceEnrollment.Start(Guid.NewGuid(), Guid.NewGuid(), Today);
        enrollment.TakeDue(steps, Today).Select(step => step.Text).ShouldBe(["Intro"]);
        enrollment.TakeDue(steps, Today.AddDays(2)).ShouldBeEmpty();
        enrollment.TakeDue(steps, Today.AddDays(9)).Select(step => step.Text).ShouldBe(["Call", "Follow up"]);
        enrollment.Status.ShouldBe(EnrollmentStatus.Finished);
        enrollment.TakeDue(steps, Today.AddDays(30)).ShouldBeEmpty();
    }

    [Fact]
    public void Suppression_blocks_an_address_or_a_whole_domain()
    {
        CrmSuppression.Create("Legal@Fernhill.example", "Asked not to be contacted").Blocks("legal@fernhill.example").ShouldBeTrue();
        CrmSuppression domain = CrmSuppression.Create("https://competitor.example", "Competitor domain");
        domain.Value.ShouldBe("competitor.example");
        domain.Blocks("anyone@competitor.example").ShouldBeTrue();
        domain.Blocks("anyone@other.example").ShouldBeFalse();
    }

    [Fact]
    public void A_business_hours_clock_skips_nights_and_weekends()
    {
        // Friday 17:00 plus 2 working hours: one hour on Friday, one on Monday.
        CrmSlaPolicy.AddWorkingMinutes(new DateTime(2026, 11, 27, 17, 0, 0), 120, businessHoursOnly: true).ShouldBe(new DateTime(2026, 11, 30, 10, 0, 0));
        CrmSlaPolicy.AddWorkingMinutes(new DateTime(2026, 11, 28, 8, 0, 0), 30, businessHoursOnly: true).ShouldBe(new DateTime(2026, 11, 30, 9, 30, 0));
        CrmSlaPolicy.AddWorkingMinutes(new DateTime(2026, 11, 27, 17, 0, 0), 120, businessHoursOnly: false).ShouldBe(new DateTime(2026, 11, 27, 19, 0, 0));
    }

    [Fact]
    public void A_ticket_counts_its_first_response_and_a_missed_deadline()
    {
        var ticket = CrmTicket.Raise(1001, Guid.NewGuid(), "SSO fails", null, null, TicketPriority.Urgent, null, Now, Now.AddMinutes(30), Now.AddHours(4));
        ticket.Breached(Now.AddMinutes(10)).ShouldBeFalse();
        ticket.Breached(Now.AddMinutes(45)).ShouldBeTrue();
        ticket.Move(TicketStatus.Open, Now.AddMinutes(10));
        ticket.FirstResponseAt.ShouldBe(Now.AddMinutes(10));
        ticket.Move(TicketStatus.Resolved, Now.AddHours(2));
        ticket.Breached(Now.AddDays(1)).ShouldBeFalse();
    }

    [Fact]
    public void The_csv_reader_handles_quotes_line_breaks_and_semicolons()
    {
        List<List<string>> rows = Csv.Parse("﻿Company,Notes\r\n\"Kestrel, Finance\",\"Said \"\"yes\"\"\nlater\"\r\n\r\nAtlas,\n");
        rows.Count.ShouldBe(3);
        rows[1].ShouldBe(["Kestrel, Finance", "Said \"yes\"\nlater"]);
        rows[2].ShouldBe(["Atlas", ""]);
        Csv.Parse("Company;City\nAtlas;Gurugram")[1].ShouldBe(["Atlas", "Gurugram"]);

        ImportPreview preview = CompanyService.Preview("Company Name,Website,First Name,Seniority\nAtlas,atlas.example,Dev,Senior");
        preview.Rows.ShouldBe(1);
        preview.Columns.Select(column => column.Field).ShouldBe(["company", "website", "firstName", null]);
    }
}

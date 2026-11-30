using Gggs.Data;
using Gggs.Modules.Crm.Application;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Employee.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gggs.DevSeed;

/// <summary>
/// CRM demo data through the CRM's own services: territories, competitors, prospects, leads in every
/// state, deals across the pipeline (some won, one lost), presales, estimates, proposals, campaigns,
/// sequences, tickets and targets. Skipped when the organisation already has deals.
/// </summary>
internal static class CrmDemo
{
    public static async Task SeedAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        if (await db.Set<CrmDeal>().AnyAsync())
        {
            Console.WriteLine("CRM deals already present.");
            return;
        }

        IReadOnlyDictionary<string, Guid> people = await scope.GetRequiredService<IEmployeeDirectory>().ResolveCodesAsync(["EMP00001", "EMP00002", "EMP00003", "EMP00004", "EMP00006"]);
        if (people.Count < 5)
        {
            Console.WriteLine("Demo employees EMP00001-EMP00004 and EMP00006 missing; skipping CRM.");
            return;
        }

        Guid anita = people["EMP00001"], vikram = people["EMP00002"], meera = people["EMP00003"], arjun = people["EMP00004"], sara = people["EMP00006"];
        CancellationToken ct = CancellationToken.None;
        SetupService setup = scope.GetRequiredService<SetupService>();
        CompanyService companies = scope.GetRequiredService<CompanyService>();
        LeadService leads = scope.GetRequiredService<LeadService>();
        DealService deals = scope.GetRequiredService<DealService>();
        PresalesService presales = scope.GetRequiredService<PresalesService>();
        MarketingService marketing = scope.GetRequiredService<MarketingService>();
        SuccessService success = scope.GetRequiredService<SuccessService>();
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);

        CrmOptions options = await setup.OptionsAsync(ct);
        Guid Stage(int index) => options.Stages.Where(stage => stage.Kind == StageKind.Open).ElementAt(index).Id;

        HashSet<string> territories = [.. options.Territories.Select(row => row.Name)];
        foreach (TerritoryBody territory in new[]
        {
            new TerritoryBody("West India", "Mumbai, Pune, Ahmedabad, Vadodara, Goa, Maharashtra, Gujarat", vikram),
            new TerritoryBody("South India", "Bengaluru, Chennai, Hyderabad, Kochi, Karnataka, Tamil Nadu, Telangana", sara),
            new TerritoryBody("North India", "Delhi, Gurugram, Noida, Chandigarh, Haryana", anita),
        }.Where(row => !territories.Contains(row.Name)))
        {
            await setup.SaveTerritoryAsync(null, territory, ct);
        }

        IReadOnlyList<CompetitorItem> rivals = await success.SaveCompetitorAsync(null, new CompetitorBody("Vertex Digital", "vertexdigital.example", "Large bench; fast to staff", "Junior-heavy teams; change requests priced high", "Lead with a named senior team and a fixed-price first phase"), ct);
        rivals = await success.SaveCompetitorAsync(null, new CompetitorBody("CodeHarbor Labs", "codeharbor.example", "Strong mobile design", "No round-the-clock support", "Bundle the support contract and its SLA"), ct);
        rivals = await success.SaveCompetitorAsync(null, new CompetitorBody("BluePrint Systems", "blueprint.example", "Cheapest day rates", "Offshore only; weak in banking", "Show banking references and the on-site option"), ct);
        Guid vertex = rivals.Single(row => row.Name == "Vertex Digital").Id, codeharbor = rivals.Single(row => row.Name == "CodeHarbor Labs").Id;

        CampaignDetail webinar = await marketing.SaveCampaignAsync(null, new CampaignBody("Banking modernisation webinar", CampaignType.Webinar, CampaignStatus.Active, anita, today.AddDays(-40), today.AddDays(20), 350_000m, 4200, 1890, 412, "Live session on loan origination and KYC, with the recording sent to everyone registered."), ct);
        CampaignDetail retail = await marketing.SaveCampaignAsync(null, new CampaignBody("Retail replatform email series", CampaignType.Email, CampaignStatus.Active, sara, today.AddDays(-25), null, 60_000m, 2600, 1040, 180, "Four emails to retail heads of digital."), ct);
        await marketing.SaveCampaignAsync(null, new CampaignBody("Tech summit stand", CampaignType.Event, CampaignStatus.Completed, vikram, today.AddDays(-90), today.AddDays(-88), 900_000m, 640, 640, 210, "Stand at the national IT services summit."), ct);

        async Task<Guid> Company(string name, string website, string industry, string city, int size, Guid owner, LifecycleStage stage, params (string Name, string Title, string Email)[] contacts)
        {
            CompanyDetail company = await companies.SaveAsync(null, new CompanyBody(name, website, industry, city, "India", size, "+91 22 5555 0100", null, "Demo", null, null, stage, owner, null), ct);
            foreach ((string person, string title, string email) in contacts)
            {
                await companies.SaveContactAsync(company.Row.Id, null, new ContactBody(person, title, email, null, null), ct);
            }

            return company.Row.Id;
        }

        Guid kestrel = await Company("Kestrel Finance", "kestrelfin.example", "Banking & finance", "Mumbai", 1800, vikram, LifecycleStage.Opportunity, ("Rahul Desai", "CFO", "rahul.desai@kestrelfin.example"), ("Ishita Rao", "Head of Lending IT", "ishita.rao@kestrelfin.example"));
        Guid bluepeak = await Company("Bluepeak Health", "bluepeak.example", "Healthcare", "Bengaluru", 950, sara, LifecycleStage.Opportunity, ("Asha Menon", "Chief Digital Officer", "asha.menon@bluepeak.example"));
        Guid orbital = await Company("Orbital Retail", "orbitalretail.example", "Retail", "Delhi", 5400, anita, LifecycleStage.Lead, ("Priya Nair", "Head of Digital", "priya.nair@orbitalretail.example"));
        Guid tandem = await Company("Tandem Telecom", "tandemtel.example", "Telecom", "Hyderabad", 7600, sara, LifecycleStage.Opportunity, ("Suresh Babu", "VP Network Operations", "suresh.babu@tandemtel.example"));
        Guid cedar = await Company("Cedar Pharma", "cedarpharma.example", "Pharma", "Vadodara", 2600, vikram, LifecycleStage.Opportunity, ("Meera Joshi", "Director IT", "meera.joshi@cedarpharma.example"));
        Guid atlas = await Company("Atlas Infra", "atlasinfra.example", "Construction", "Gurugram", 3900, anita, LifecycleStage.Opportunity, ("Dev Patel", "Procurement Lead", "dev.patel@atlasinfra.example"));
        Guid meridian = await Company("Meridian Foods", "meridianfoods.example", "Food & FMCG", "Ahmedabad", 1200, vikram, LifecycleStage.Targeted, ("Ananya Iyer", "IT Manager", "ananya.iyer@meridianfoods.example"));
        Guid silverline = await Company("Silverline Insurance", "silverline.example", "Insurance", "Chennai", 2100, sara, LifecycleStage.Opportunity, ("Gita Raman", "CTO", "gita.raman@silverline.example"));
        Guid quanta = await Company("Quanta Motors", "quantamotors.example", "Automotive", "Chennai", 8800, sara, LifecycleStage.Verified, ("Rohit Bansal", "VP Operations", "rohit.bansal@quantamotors.example"));
        await Company("Lumen Energy", "lumenenergy.example", "Energy", "Pune", 1500, vikram, LifecycleStage.Raw);
        await Company("Harbor Learning", "harborlearn.example", "Education", "Noida", 420, anita, LifecycleStage.Lead, ("Karan Gill", "CTO", "karan@harborlearn.example"));

        // Leads: a few waiting in the inbound queue, the rest owned and in progress.
        await leads.SaveAsync(null, new LeadBody("Nikhil Arora", "GM Technology", "nikhil@crestview.example", null, null, "Crestview Hotels", "Website", null, "We need a guest app and a new booking engine. Budget approved for Q1.", null), ct);
        await leads.SaveAsync(null, new LeadBody("Laura Chen", "Head of Payments", "laura.chen@fernhill.example", null, null, "Fernhill Bank", "Advertising", null, "Interested in your UPI reconciliation case study.", null), ct);
        await leads.SaveAsync(null, new LeadBody("Omar Siddiqui", "IT Manager", "omar@duneretail.example", null, null, "Dune Retail", "Webinar", webinar.Row.Id, "Asked about moving off a hosted shop during the Q&A.", null), ct);
        LeadDetail priya = await leads.SaveAsync(null, new LeadBody("Priya Nair", "Head of Digital", "priya.nair@orbitalretail.example", null, orbital, null, "Webinar", webinar.Row.Id, "Evaluating three vendors for Q1.", anita), ct);
        await leads.StatusAsync(priya.Row.Id, LeadStatus.Interested, ct);
        await leads.SignalsAsync(priya.Row.Id, ["pricing", "emails"], ct);
        LeadDetail karan = await leads.SaveAsync(null, new LeadBody("Karan Gill", "CTO", "karan@harborlearn.example", null, null, "Harbor Learning", "Referral", null, "Wants support for their learning platform.", anita), ct);
        await leads.StatusAsync(karan.Row.Id, LeadStatus.Qualified, ct);
        LeadDetail ananya = await leads.SaveAsync(null, new LeadBody("Ananya Iyer", "IT Manager", "ananya.iyer@meridianfoods.example", null, meridian, null, "Email campaign", retail.Row.Id, null, vikram), ct);
        await leads.StatusAsync(ananya.Row.Id, LeadStatus.Contacted, ct);
        await leads.SaveAsync(null, new LeadBody("Rohit Bansal", "VP Operations", "rohit.bansal@quantamotors.example", null, quanta, null, "Prospect import", null, null, sara), ct);
        LeadDetail pixel = await leads.SaveAsync(null, new LeadBody("Sam Wilson", "Founder", "pixelstudio@gmail.com", null, null, "Pixel Studio", "Website", null, "Looking for a cheap website.", vikram), ct);
        await leads.DisqualifyAsync(pixel.Row.Id, "No budget", ct);

        IReadOnlyList<SequenceItem> sequences = await marketing.SaveSequenceAsync(null, new SequenceBody("New inbound, four touches", "For fresh enquiries.",
        [
            new SequenceStep(0, SequenceStepKind.Email, "Thank them and share a short case study"),
            new SequenceStep(2, SequenceStepKind.Call, "Call and log the outcome"),
            new SequenceStep(5, SequenceStepKind.Email, "Two-line follow-up with a meeting link"),
            new SequenceStep(9, SequenceStepKind.LinkedIn, "Connect and comment on their latest post"),
        ], true), ct);
        await marketing.SaveSequenceAsync(null, new SequenceBody("Webinar follow-up", "For people who registered.",
        [
            new SequenceStep(0, SequenceStepKind.Email, "Send the recording and slides"),
            new SequenceStep(3, SequenceStepKind.Email, "Invite them to a 30-minute assessment"),
            new SequenceStep(7, SequenceStepKind.Call, "Call those who opened twice"),
        ], true), ct);
        await leads.EnrollAsync(ananya.Row.Id, sequences.Single(row => row.Name.StartsWith("New inbound", StringComparison.Ordinal)).Id, ct);
        await marketing.SuppressAsync(new SuppressionBody("pixelstudio@gmail.com", "Unsubscribed"), ct);
        await marketing.SuppressAsync(new SuppressionBody("competitor.example", "Competitor domain"), ct);
        await marketing.SaveAudienceAsync(null, new AudienceBody("Banking decision makers", "Directors and above at banks and insurers.", new AudienceFilter(["Banking & finance", "Insurance"], [], [], "director, head, chief, cto, cfo", null)), ct);
        await marketing.SaveAudienceAsync(null, new AudienceBody("Customers in South India", null, new AudienceFilter([], [LifecycleStage.Customer], [], null, null)), ct);

        DealBody Deal(string name, Guid company, decimal amount, int closeInDays, Guid owner, int stage, string source, Guid? campaign = null, Guid[]? rivalsOnDeal = null, string? next = null, string? need = null)
            => new(name, company, null, amount, "INR", today.AddDays(closeInDays), next, source, need, campaign, rivalsOnDeal ?? [], owner, Stage(stage));

        DealDetail portal = await deals.SaveAsync(null, Deal("Loan origination portal", kestrel, 4_246_000m, 18, vikram, 4, "Webinar", webinar.Row.Id, [vertex], "CFO sign-off on phased payments",
            "Core banking APIs, maker-checker approvals and a credit bureau pull for 40,000 applications a month; phased go-live."), ct);
        DealDetail patient = await deals.SaveAsync(null, Deal("Patient app rebuild", bluepeak, 2_800_000m, 45, sara, 3, "Existing customer", null, [codeharbor], "Walk the CDO through the proposal"), ct);
        await deals.SaveAsync(null, Deal("Network operations dashboard", tandem, 1_650_000m, 60, sara, 2, "Outbound", null, null, "Presales to finish the estimate"), ct);
        await deals.SaveAsync(null, Deal("QA automation", cedar, 900_000m, 72, vikram, 1, "Referral", null, null, "Requirements workshop"), ct);
        await deals.SaveAsync(null, Deal("Site ERP integration", atlas, 2_200_000m, 95, anita, 0, "Event", null, null, "Discovery call booked"), ct);
        await deals.SaveAsync(null, Deal("E-commerce replatform", orbital, 5_600_000m, 110, anita, 0, "Email campaign", retail.Row.Id, [vertex, codeharbor], "Map the current stack"), ct);
        await deals.SaveAsync(null, Deal("Claims AI pilot", silverline, 1_200_000m, 23, sara, 3, "Existing customer", null, null, "Proof of concept results meeting"), ct);
        await deals.SaveAsync(null, Deal("Data lake", meridian, 1_900_000m, 88, vikram, 1, "Outbound", null, null, "Chase the IT manager for data sources"), ct);
        DealDetail policy = await deals.SaveAsync(null, Deal("Policy portal", silverline, 3_100_000m, -30, sara, 4, "Outbound", null, [vertex]), ct);
        await deals.WinAsync(policy.Row.Id, ct);
        DealDetail dealer = await deals.SaveAsync(null, Deal("Dealer app", quanta, 1_800_000m, -20, sara, 3, "Outbound"), ct);
        await deals.LoseAsync(dealer.Row.Id, new LoseBody("Price", rivals.Single(row => row.Name == "BluePrint Systems").Id), ct);

        await deals.LogAsync(new ActivityBody(ActivityKind.Meeting, "Commercial review with the CFO; asked for phased payments over three milestones.", portal.Row.Id, null, null, null, null), ct);
        await deals.LogAsync(new ActivityBody(ActivityKind.Task, "Call Rahul Desai about phased payments", portal.Row.Id, null, null, vikram, today), ct);
        await deals.LogAsync(new ActivityBody(ActivityKind.Call, "The CDO wants the offline booking flow demoed before sign-off.", patient.Row.Id, null, null, null, null), ct);
        await deals.LogAsync(new ActivityBody(ActivityKind.Task, "Send the support tiers to Bluepeak", patient.Row.Id, null, null, sara, today.AddDays(1)), ct);

        await presales.SaveRequestAsync(null, new PresalesBody(portal.Row.Id, "Solution for the loan origination portal", portal.Description, TicketPriority.High, meera, today.AddDays(3)), ct);
        await presales.SaveRequestAsync(null, new PresalesBody(patient.Row.Id, "Patient app architecture review", "React Native today; offline appointment booking; a bridge to the lab system.", TicketPriority.High, arjun, today.AddDays(6)), ct);
        EstimateDetail estimate = await presales.SaveEstimateAsync(null, new EstimateBody(portal.Row.Id,
        [
            new EstimateLine("Solution architect", 80, 3200), new EstimateLine("Senior developer", 480, 2200), new EstimateLine("Developer", 640, 1600),
            new EstimateLine("QA engineer", 240, 1400), new EstimateLine("Project manager", 160, 2600),
        ], 10, 25, "Customer provides test data and a staging core banking endpoint."), ct);
        await presales.SubmitEstimateAsync(estimate.Row.Id, ct);
        ProposalDetail proposal = await presales.SaveProposalAsync(null, new ProposalBody(portal.Row.Id, "Loan origination portal", estimate.Row.Id, 0, "INR", 8, today.AddDays(30),
            "Design, build and roll out the loan origination portal in two phases: retail loans first, then SME loans.", "Prices exclude GST. Payment 30 days from invoice."), ct);
        await presales.SubmitProposalAsync(proposal.Row.Id, ct);
        await presales.SendProposalAsync(proposal.Row.Id, ct);

        await success.RaiseAsync(new TicketBody(silverline, "Single sign-on fails for agents", "Since this morning's release agents see an error page.", "Gita Raman", TicketPriority.Urgent, arjun), ct);
        await success.RaiseAsync(new TicketBody(silverline, "Report export is slow", null, null, TicketPriority.Normal, meera), ct);

        CrmSettings settings = await db.Set<CrmSettings>().AsNoTracking().FirstAsync(ct);
        (int year, int quarter) = settings.QuarterOf(today);
        foreach ((Guid owner, decimal amount) in new[] { (anita, 12_000_000m), (vikram, 9_000_000m), (sara, 8_000_000m) })
        {
            await setup.SaveTargetAsync(new TargetBody(owner, year, quarter, amount), ct);
        }

        Console.WriteLine("CRM: 11 companies, 8 leads, 10 deals, 2 presales requests, an estimate, a proposal, 3 campaigns, 2 sequences and 2 tickets.");
    }
}

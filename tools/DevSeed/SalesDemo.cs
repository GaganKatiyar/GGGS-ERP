using Gggs.Data;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Organization.Domain;
using Gggs.Modules.Sales.Application;
using Gggs.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ClientEntity = Gggs.Modules.Client.Domain.Client;

namespace Gggs.DevSeed;

/// <summary>
/// The customer demo's sales bookings (run only with <c>--demo</c>): won deals for the existing customers,
/// saved through the booking service so its validation and numbering apply. Three stay as drafts with
/// the sales manager; two are submitted and wait in Sales > Approvals.
/// </summary>
internal static class SalesDemo
{
    public static async Task SeedAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        if (await db.Set<SalesBooking>().AnyAsync())
        {
            Console.WriteLine("Sales bookings already present.");
            return;
        }

        IReadOnlyDictionary<string, Guid> people = await scope.GetRequiredService<IEmployeeDirectory>().ResolveCodesAsync(["EMP00120", "EMP00121", "EMP00122"]);
        Dictionary<string, Guid> clients = await db.Set<ClientEntity>().ToDictionaryAsync(client => client.Code, client => client.Id);
        Guid? delivery = await db.Set<Department>().Where(department => department.Code == "D-TS").Select(department => (Guid?)department.Id).FirstOrDefaultAsync();
        if (people.Count < 3 || delivery is null || !clients.ContainsKey("NORTHWIND"))
        {
            Console.WriteLine("Demo sales people or customers missing; skipping sales bookings.");
            return;
        }

        Guid rahul = people["EMP00120"], ananya = people["EMP00121"], karthik = people["EMP00122"];
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        BookingService bookings = scope.GetRequiredService<BookingService>();

        BookingBody Body(string type, Guid owner, Guid? support, string client, string title, EngagementModel model, string currency, decimal value, decimal? hours, string location, string[] offerings,
            BookingMilestone[]? milestones = null, BookingRate[]? rates = null, string? po = null) => new(
            type, owner, support, null, null, clients[client], null, null, null, title, today.AddDays(14), today.AddMonths(model == EngagementModel.FixedPrice ? 5 : 12),
            po, po is null ? null : today.AddDays(-3), delivery, model, location, offerings, currency, 30, value, hours,
            model == EngagementModel.TimeAndMaterial ? BillingPeriod.Monthly : BillingPeriod.OneTime, milestones, rates,
            "Kick-off with the customer's product owner in the first week.", "Invoice to the accounts payable contact on the customer record.", null);

        var saved = new List<Guid>
        {
            (await bookings.SaveAsync(null, Body("NEW_ORDER", rahul, ananya, "NORTHWIND", "Northwind loyalty and rewards platform", EngagementModel.FixedPrice, "INR", 9_600_000m, 2400m, "OFFSHORE",
                ["INDUSTRY_RETAIL"], milestones:
                [
                    new BookingMilestone("Discovery and design sign-off", 20m, MilestoneDueRule.Immediate, today.AddMonths(1)),
                    new BookingMilestone("MVP release", 50m, MilestoneDueRule.Immediate, today.AddMonths(3)),
                    new BookingMilestone("Go-live and hypercare", 30m, MilestoneDueRule.Immediate, today.AddMonths(5)),
                ], po: "NW-PO-2026-118"), CancellationToken.None)).Booking.Id,
            (await bookings.SaveAsync(null, Body("ADDITIONAL_SCOPE_OR_MODULE", ananya, rahul, "ASTER", "Aster data platform - two more engineers", EngagementModel.TimeAndMaterial, "USD", 168_000m, null, "OFFSHORE",
                ["INDUSTRY_RETAIL"], rates: [new BookingRate("Senior engineer", BillingUnit.PerHour, 42m, 160m, null, 2000m), new BookingRate("QA engineer", BillingUnit.PerHour, 30m, 160m, null, 2800m)]), CancellationToken.None)).Booking.Id,
            (await bookings.SaveAsync(null, Body("CONTRACT_EXTENSION", karthik, rahul, "HALCYON", "Halcyon freight portal - support extension", EngagementModel.TimeAndMaterial, "USD", 96_000m, null, "HYBRID",
                ["INDUSTRY_MANUFACTURING_AND_LOGISTICS"], rates: [new BookingRate("Support engineer", BillingUnit.PerHour, 32m, 160m, null, 3000m)]), CancellationToken.None)).Booking.Id,
            (await bookings.SaveAsync(null, Body("NEW_ORDER", rahul, karthik, "BRIGHTWAVE", "Brightwave claims automation - phase 2", EngagementModel.FixedPrice, "INR", 6_200_000m, 1800m, "OFFSHORE",
                ["INDUSTRY_INSURANCE"], milestones:
                [
                    new BookingMilestone("Solution design", 30m, MilestoneDueRule.Immediate, today.AddMonths(1)),
                    new BookingMilestone("User acceptance", 70m, MilestoneDueRule.Immediate, today.AddMonths(4)),
                ], po: "BW/IT/2026/044"), CancellationToken.None)).Booking.Id,
            (await bookings.SaveAsync(null, Body("CHANGE_REQUEST", ananya, null, "NORTHWIND", "Northwind commerce - gift cards change request", EngagementModel.FixedPrice, "INR", 600_000m, 160m, "OFFSHORE",
                ["INDUSTRY_RETAIL"], milestones: [new BookingMilestone("Gift cards live", 100m, MilestoneDueRule.Immediate, today.AddMonths(2))]), CancellationToken.None)).Booking.Id,
        };

        // The first two go to approval, as their owners would send them.
        List<SalesBooking> submitted = await db.Set<SalesBooking>().Where(booking => saved.Take(2).Contains(booking.Id)).ToListAsync();
        foreach (SalesBooking booking in submitted)
        {
            booking.Submit(DateTime.UtcNow);
        }

        await db.SaveChangesAsync();
        Console.WriteLine($"Sales bookings: {saved.Count} recorded, {submitted.Count} waiting for approval.");
    }
}

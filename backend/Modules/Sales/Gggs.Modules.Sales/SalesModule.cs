using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Modules.Sales.Application;
using Gggs.Modules.Sales.Domain;
using Microsoft.AspNetCore.Http;

namespace Gggs.Modules.Sales;

/// <summary>Sales bookings: recorded by sales, approved into customers, projects and billing milestones.</summary>
public sealed class SalesModule : IModule
{
    private static readonly string[] AnySales = [Permissions.Sales.BookingCreate, Permissions.Sales.BookingViewAll, Permissions.Sales.BookingApprove];

    public string Name => "sales";

    public void AddServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<FormFieldService>();
        services.AddScoped<BookingService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<MilestoneService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/sales").WithTags("Sales");

        // Bookings
        group.MapGet("/bookings", async ([AsParameters] BookingQuery query, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(query, ct)))
            .WithName("ListBookings").RequirePermission(AnySales);
        group.MapGet("/bookings/{id:guid}", async (Guid id, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.GetAsync(id, ct)))
            .WithName("GetBooking").RequirePermission(AnySales);
        group.MapPost("/bookings", async (BookingBody body, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(null, body, ct)))
            .WithName("CreateBooking").RequirePermission(Permissions.Sales.BookingCreate);
        group.MapPut("/bookings/{id:guid}", async (Guid id, BookingBody body, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(id, body, ct)))
            .WithName("UpdateBooking").RequirePermission(Permissions.Sales.BookingCreate, Permissions.Sales.BookingApprove);
        group.MapPost("/bookings/{id:guid}/submit", async (Guid id, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.SubmitAsync(id, ct)))
            .WithName("SubmitBooking").RequirePermission(Permissions.Sales.BookingCreate);
        group.MapPost("/bookings/{id:guid}/withdraw", async (Guid id, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.WithdrawAsync(id, ct)))
            .WithName("WithdrawBooking").RequirePermission(Permissions.Sales.BookingCreate);
        group.MapDelete("/bookings/{id:guid}", async (Guid id, BookingService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, ct);
                return TypedResults.NoContent();
            })
            .WithName("DeleteBooking").RequirePermission(Permissions.Sales.BookingCreate, Permissions.Sales.BookingDelete);

        // Files
        group.MapPost("/bookings/{id:guid}/attachments", async (Guid id, IFormFile file, [Microsoft.AspNetCore.Mvc.FromForm] AttachmentPurpose purpose, [Microsoft.AspNetCore.Mvc.FromForm] string? documentTypeCode, BookingService service, CancellationToken ct) =>
                TypedResults.Ok(await service.AttachAsync(id, purpose, documentTypeCode, new IncomingBookingFile(file.FileName, file.Length, file.OpenReadStream), ct)))
            .WithName("AttachBookingFile").RequirePermission(Permissions.Sales.BookingCreate, Permissions.Sales.BookingApprove)
            .DisableAntiforgery(); // Guarded by the X-CSRF header check (BrowserRequestGuard), as every cookie write is.
        group.MapDelete("/bookings/{id:guid}/attachments/{attachmentId:guid}", async (Guid id, Guid attachmentId, BookingService service, CancellationToken ct) =>
            {
                await service.RemoveAttachmentAsync(id, attachmentId, ct);
                return TypedResults.NoContent();
            })
            .WithName("RemoveBookingFile").RequirePermission(Permissions.Sales.BookingCreate, Permissions.Sales.BookingApprove);
        group.MapGet("/bookings/{id:guid}/attachments/{attachmentId:guid}/content", async (Guid id, Guid attachmentId, BookingService service, CancellationToken ct) =>
            {
                BookingFileContent file = await service.OpenAttachmentAsync(id, attachmentId, ct);
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("OpenBookingFile").RequirePermission(AnySales);

        // Look-ups for the form
        group.MapGet("/customers", async (BookingService service, CancellationToken ct) => TypedResults.Ok(await service.CustomersAsync(ct)))
            .WithName("SalesCustomers").RequirePermission(AnySales);
        group.MapGet("/customers/{id:guid}", async (Guid id, BookingService service, CancellationToken ct) => TypedResults.Ok(await service.CustomerAsync(id, ct)))
            .WithName("SalesCustomer").RequirePermission(AnySales);
        group.MapGet("/partners", async (BookingService service, CancellationToken ct) => TypedResults.Ok(await service.PartnersAsync(ct)))
            .WithName("SalesPartners").RequirePermission(AnySales);
        group.MapGet("/companies", async (BookingService service, CancellationToken ct) => TypedResults.Ok(await service.CompaniesAsync(ct)))
            .WithName("SalesCompanies").RequirePermission(AnySales);
        group.MapPost("/billing-calendar", (CalendarBody body) => TypedResults.Ok(BillingCalendar.Generate(body.StartDate, body.EndDate, body.Period)))
            .WithName("BillingCalendar").RequirePermission(AnySales);

        // Billing milestones across customers
        group.MapGet("/milestones", async (MilestoneService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .WithName("ListBillingMilestones").RequirePermission(AnySales);

        // Approvals
        group.MapGet("/approvals/{id:guid}/setup", async (Guid id, ApprovalService service, CancellationToken ct) => TypedResults.Ok(await service.SetupAsync(id, ct)))
            .WithName("BookingSetup").RequirePermission(Permissions.Sales.BookingApprove);
        group.MapPut("/approvals/{id:guid}/setup", async (Guid id, BookingSetup body, ApprovalService service, CancellationToken ct) => TypedResults.Ok(await service.SaveSetupAsync(id, body, ct)))
            .WithName("SaveBookingSetup").RequirePermission(Permissions.Sales.BookingApprove);
        group.MapPost("/approvals/{id:guid}/approve", async (Guid id, DecisionBody body, ApprovalService service, CancellationToken ct) => TypedResults.Ok(await service.ApproveAsync(id, body, ct)))
            .WithName("ApproveBooking").RequirePermission(Permissions.Sales.BookingApprove);
        group.MapPost("/approvals/{id:guid}/return", async (Guid id, DecisionBody body, ApprovalService service, CancellationToken ct) => TypedResults.Ok(await service.ReturnAsync(id, body, reject: false, ct)))
            .WithName("ReturnBooking").RequirePermission(Permissions.Sales.BookingApprove);
        group.MapPost("/approvals/{id:guid}/reject", async (Guid id, DecisionBody body, ApprovalService service, CancellationToken ct) => TypedResults.Ok(await service.ReturnAsync(id, body, reject: true, ct)))
            .WithName("RejectBooking").RequirePermission(Permissions.Sales.BookingApprove);

        // Form fields
        group.MapGet("/form-fields", async (bool? includeRemoved, FormFieldService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(includeRemoved == true, ct)))
            .WithName("ListBookingFormFields").RequirePermission([.. AnySales, Permissions.Admin.CustomFieldManage]);
        group.MapPost("/form-fields", async (FormFieldBody body, FormFieldService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(null, body, ct)))
            .WithName("AddBookingFormField").RequirePermission(Permissions.Admin.CustomFieldManage);
        group.MapPut("/form-fields/{id:guid}", async (Guid id, FormFieldBody body, FormFieldService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(id, body, ct)))
            .WithName("UpdateBookingFormField").RequirePermission(Permissions.Admin.CustomFieldManage);
        group.MapPut("/form-fields/{id:guid}/config", async (Guid id, FormFieldConfigBody body, FormFieldService service, CancellationToken ct) => TypedResults.Ok(await service.ConfigureAsync(id, body, ct)))
            .WithName("ConfigureBookingFormField").RequirePermission(Permissions.Admin.CustomFieldManage);
        group.MapPost("/form-fields/{id:guid}/remove", async (Guid id, FormFieldService service, CancellationToken ct) => TypedResults.Ok(await service.RemoveAsync(id, remove: true, ct)))
            .WithName("RemoveBookingFormField").RequirePermission(Permissions.Admin.CustomFieldManage);
        group.MapPost("/form-fields/{id:guid}/restore", async (Guid id, FormFieldService service, CancellationToken ct) => TypedResults.Ok(await service.RemoveAsync(id, remove: false, ct)))
            .WithName("RestoreBookingFormField").RequirePermission(Permissions.Admin.CustomFieldManage);
    }
}

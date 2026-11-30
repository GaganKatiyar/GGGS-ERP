namespace Gggs.Modules.Crm.Contracts;

/// <summary>
/// How Sales keeps a won deal up to date with the booking raised from it (ADR-12). A won deal opens
/// Add booking already filled in; approving that booking creates the customer and the project, and
/// the deal points at both. Both calls write into the caller's unit of work and save nothing.
/// </summary>
public interface ICrmDealLinks
{
    /// <summary>A booking was recorded from the deal. Unknown deals are ignored.</summary>
    Task BookingRecordedAsync(Guid dealId, Guid bookingId, string bookingReference, CancellationToken cancellationToken = default);

    /// <summary>The booking was approved: the deal's company is now this customer, delivered by this project.</summary>
    Task BookingApprovedAsync(Guid bookingId, Guid clientId, Guid projectId, CancellationToken cancellationToken = default);
}

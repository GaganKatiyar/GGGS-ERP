using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.ProjectFinancials.Domain;
using Shouldly;

namespace Gggs.Money.UnitTests;

/// <summary>Collecting a sent invoice: part payments, write-offs, disputes, and when it counts as paid.</summary>
public sealed class InvoiceCollectionTests
{
    private static readonly DateOnly Day = new(2026, 11, 27);

    private static ProjectInvoice Sent(decimal amount = 20000m, decimal tax = 0m)
    {
        ProjectInvoice invoice = ProjectInvoice.Raise(Guid.NewGuid(), "HAL/2611/0002", new InvoiceDetails(Day.AddDays(-30), Day.AddDays(-1), null, null, amount, tax, null, null));
        invoice.SendTo("ap@customer.example", Day.AddDays(-30));
        return invoice;
    }

    [Fact]
    public void APartPayment_LeavesTheRestOutstanding_AndTheLastOneSettlesIt()
    {
        ProjectInvoice invoice = Sent();
        InvoicePayment first = InvoicePayment.Record(invoice, new PaymentDetails(Day, "Wire transfer", 9000m, 1000m, 0m, 860_000m, "UTR1", null), null);
        first.Applied.ShouldBe(10000m, "TDS counts as paid");
        invoice.ApplyPayment(first.Applied, Day);

        invoice.Status.ShouldBe(InvoiceStatus.Sent);
        invoice.Outstanding.ShouldBe(10000m);
        invoice.IsOverdue(Day).ShouldBeTrue();

        invoice.ApplyPayment(9990m, Day);
        invoice.WriteOff(10m, Day);
        invoice.Status.ShouldBe(InvoiceStatus.Paid);
        invoice.PaidOn.ShouldBe(Day);
        invoice.WrittenOffAmount.ShouldBe(10m);
    }

    [Fact]
    public void MoreThanWasDue_IsKeptAsExcess()
    {
        ProjectInvoice invoice = Sent(1000m, 180m);
        invoice.ApplyPayment(1200m, Day);
        invoice.Status.ShouldBe(InvoiceStatus.Paid);
        invoice.Outstanding.ShouldBe(-20m);
    }

    [Fact]
    public void AWriteOff_CannotExceedWhatIsOutstanding()
    {
        ProjectInvoice invoice = Sent(1000m);
        Should.Throw<DomainRuleException>(() => invoice.WriteOff(1000.01m, Day)).ErrorCode.ShouldBe("WRITE_OFF_AMOUNT");
    }

    [Fact]
    public void ADisputedInvoice_IsNotPastDue_AndIsNotPaidUntilTheDisputeEnds()
    {
        ProjectInvoice invoice = Sent(1000m);
        invoice.Dispute();
        invoice.IsOverdue(Day).ShouldBeFalse("past-due days pause during a dispute");
        Should.Throw<DomainRuleException>(() => invoice.Dispute()).ErrorCode.ShouldBe("DISPUTE_STATE");

        invoice.ApplyPayment(1000m, Day);
        invoice.Status.ShouldBe(InvoiceStatus.Sent, "a dispute keeps it open");
        invoice.EndDispute();
        invoice.SettleIfCleared(Day);
        invoice.Status.ShouldBe(InvoiceStatus.Paid);
    }

    [Fact]
    public void APartPaidInvoice_CannotBeCancelled_AndADisputeResolves()
    {
        ProjectInvoice invoice = Sent(1000m);
        invoice.ApplyPayment(100m, Day);
        Should.Throw<DomainRuleException>(() => invoice.Cancel()).ErrorCode.ShouldBe("INVOICE_STATE");

        InvoiceDispute dispute = InvoiceDispute.Raise(invoice, Day, "Hours or quantity", 300m, null, "Two days were not worked");
        dispute.IsOpen.ShouldBeTrue();
        dispute.Resolve(Day, DisputeOutcome.CreditNote, 300m, "Agreed with the customer");
        dispute.IsOpen.ShouldBeFalse();
        Should.Throw<DomainRuleException>(() => dispute.Resolve(Day, DisputeOutcome.Accepted, null, "again")).ErrorCode.ShouldBe("DISPUTE_STATE");
    }
}

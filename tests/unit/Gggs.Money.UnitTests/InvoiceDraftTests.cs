using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.ProjectFinancials.Domain;
using Shouldly;

namespace Gggs.Money.UnitTests;

/// <summary>The invoice editor: a draft changes freely until it is generated; then its number and lines are final.</summary>
public sealed class InvoiceDraftTests
{
    private static readonly DateOnly Day = new(2026, 11, 27);

    private static ProjectInvoice Draft() => ProjectInvoice.Raise(Guid.NewGuid(), "AST/2611/0001", new InvoiceDetails(Day, Day.AddDays(15), null, null, 1000m, 0m, null, null));

    [Fact]
    public void ADraft_TakesItsDetailsAndTotals_UntilItIsGenerated()
    {
        ProjectInvoice invoice = Draft();
        invoice.EditDraft(new InvoiceDraft("AST/2611/0002", Day, Day.AddDays(30), "Aster - Data Platform Support", "PO-77", Day.AddDays(-10), InvoiceTaxMode.Igst, "Wire to [bank]", null));
        invoice.SetTotals(2000m, 360m);

        invoice.Number.ShouldBe("AST/2611/0002");
        invoice.DueDate.ShouldBe(Day.AddDays(30));
        invoice.TaxMode.ShouldBe(InvoiceTaxMode.Igst);
        invoice.Amount.ShouldBe(2000m);
        invoice.TaxAmount.ShouldBe(360m);

        invoice.Issue(Day);
        invoice.IsIssued.ShouldBeTrue();
        Should.Throw<DomainRuleException>(() => invoice.SetTotals(10m, 0m)).ErrorCode.ShouldBe("INVOICE_STATE");
        Should.Throw<DomainRuleException>(() => invoice.EditDraft(new InvoiceDraft("X", Day, Day, null, null, null, InvoiceTaxMode.None, null, null))).ErrorCode.ShouldBe("INVOICE_STATE");
    }

    [Fact]
    public void ADraft_RefusesADueDateBeforeTheInvoiceDate_AndANonPositiveTotal()
    {
        ProjectInvoice invoice = Draft();
        Should.Throw<DomainRuleException>(() => invoice.EditDraft(new InvoiceDraft("A", Day, Day.AddDays(-1), null, null, null, InvoiceTaxMode.None, null, null))).ErrorCode.ShouldBe("INVOICE_DUE");
        Should.Throw<DomainRuleException>(() => invoice.SetTotals(0m, 0m)).ErrorCode.ShouldBe("INVOICE_AMOUNT");
    }

    [Fact]
    public void SendingAnInvoice_GeneratesItToo()
    {
        ProjectInvoice invoice = Draft();
        invoice.SendTo("accounts@example.com", Day);
        invoice.IssuedOn.ShouldBe(Day);
        invoice.Status.ShouldBe(InvoiceStatus.Sent);
    }

    [Fact]
    public void ALine_FollowsQuantityTimesRate_AndKeepsItsUnit()
    {
        ProjectInvoiceLine line = ProjectInvoiceLine.Added(Guid.NewGuid(), Guid.NewGuid(), "Travel and stay", 1, "Fixed", 450.5m);
        line.Kind.ShouldBe(InvoiceLineKind.Other);
        line.Amount.ShouldBe(450.5m);

        line.Change("Developer", 70, "Man Hours", 28.25m);
        line.Amount.ShouldBe(1977.5m);
        line.Unit.ShouldBe("Man Hours");
        Should.Throw<DomainRuleException>(() => line.Change("Developer", -1, null, 10m)).ErrorCode.ShouldBe("INVOICE_LINE");

        ProjectInvoiceLine.For(Guid.NewGuid(), Guid.NewGuid(), new PlannedLine(InvoiceLineKind.Hours, "QA", 10, 20, 200)).Unit.ShouldBe("Man Hours");
    }
}

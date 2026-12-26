using Gggs.Modules.ProjectFinancials.Domain;
using Shouldly;

namespace Gggs.Money.UnitTests;

/// <summary>A new invoice starts with the GST that fits where the customer is.</summary>
public sealed class InvoiceTaxTests
{
    private const string OurGstin = "27ABCDE1234F1Z5"; // Maharashtra

    [Theory]
    [InlineData("US", null, null, InvoiceTaxMode.None)]
    [InlineData("IN", "IN-MH", null, InvoiceTaxMode.CgstSgst)]
    [InlineData("India", "MH", null, InvoiceTaxMode.CgstSgst)]
    [InlineData("IN", "IN-KA", null, InvoiceTaxMode.Igst)]
    [InlineData("IN", null, "27AAAAA0000A1Z5", InvoiceTaxMode.CgstSgst)]
    [InlineData(null, null, "29AAAAA0000A1Z5", InvoiceTaxMode.Igst)]
    [InlineData(null, "IN-KA", null, InvoiceTaxMode.Igst)]
    [InlineData("IN", "IN-MH", "29AAAAA0000A1Z5", InvoiceTaxMode.Igst)]
    public void FollowsTheCustomersCountryAndState(string? country, string? state, string? gstin, InvoiceTaxMode expected)
    {
        InvoiceTaxAdvice advice = InvoiceTax.For(country, state, gstin, OurGstin);
        advice.Mode.ShouldBe(expected);
        advice.NeedsCheck.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, null, OurGstin, InvoiceTaxMode.None)]
    [InlineData("IN", null, OurGstin, InvoiceTaxMode.Igst)]
    [InlineData("IN", "Somewhere", OurGstin, InvoiceTaxMode.Igst)]
    [InlineData("IN", "IN-MH", null, InvoiceTaxMode.Igst)]
    public void AsksForACheck_WhenSomethingIsMissing(string? country, string? state, string? ours, InvoiceTaxMode expected)
    {
        InvoiceTaxAdvice advice = InvoiceTax.For(country, state, null, ours);
        advice.Mode.ShouldBe(expected);
        advice.NeedsCheck.ShouldBeTrue();
    }
}

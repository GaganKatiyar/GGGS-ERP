using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Client.Domain;
using Gggs.Modules.Project.Domain;
using Shouldly;
using ClientEntity = Gggs.Modules.Client.Domain.Client;
using ProjectEntity = Gggs.Modules.Project.Domain.Project;

namespace Gggs.Delivery.UnitTests;

public sealed class CustomerRuleTests
{
    private static ClientEntity NewCustomer() => ClientEntity.Create("HPC", new ClientProfile(
        "Harbor Point", null, "FINANCIAL_SERVICES", null, null, "Philadelphia", "1200 Market Street", "19107", "harborpoint.example",
        null, null, null, null, null), ClientStatus.Active);

    private static ClientCommercial Commercial(CustomerBilling billing = CustomerBilling.Direct, Guid? partner = null, int? terms = 30, DateOnly? since = null)
        => new("USA", null, "OUTREACH", "P1", since, false, billing, partner, null, "usd", terms);

    [Fact]
    public void A_B2B_customer_needs_the_partner_it_is_billed_through()
    {
        ClientEntity customer = NewCustomer();

        Should.Throw<DomainRuleException>(() => customer.SetCommercial(Commercial(CustomerBilling.Partner)))
            .ErrorCode.ShouldBe("CLIENT_PARTNER_REQUIRED");

        Guid partner = Guid.NewGuid();
        customer.SetCommercial(Commercial(CustomerBilling.Partner, partner));
        customer.PartnerId.ShouldBe(partner);
        customer.Billing.ShouldBe(CustomerBilling.Partner);
    }

    [Fact]
    public void Switching_a_customer_to_direct_billing_drops_the_partner()
    {
        ClientEntity customer = NewCustomer();
        customer.SetCommercial(Commercial(CustomerBilling.Partner, Guid.NewGuid()));

        customer.SetCommercial(Commercial(CustomerBilling.Direct, Guid.NewGuid()));

        customer.PartnerId.ShouldBeNull();
        customer.Currency.ShouldBe("USD");
    }

    [Fact]
    public void Payment_terms_stay_within_a_year_and_customer_since_keeps_the_day()
    {
        ClientEntity customer = NewCustomer();

        Should.Throw<DomainRuleException>(() => customer.SetCommercial(Commercial(terms: 400))).ErrorCode.ShouldBe("CLIENT_PAYMENT_TERMS");
        Should.Throw<DomainRuleException>(() => customer.SetCommercial(Commercial(terms: -1))).ErrorCode.ShouldBe("CLIENT_PAYMENT_TERMS");

        customer.SetCommercial(Commercial(since: new DateOnly(2017, 8, 23)));
        customer.CustomerSince.ShouldBe(new DateOnly(2017, 8, 23));
    }

    [Fact]
    public void A_contact_keeps_its_relationship_and_stakeholder_role()
    {
        var contact = ClientContact.Create(Guid.NewGuid(), new ContactProfile(
            "Ethan Cole", "VP Technology", "ethan@harborpoint.example", null, null, null, "Mr.", "DELIVERY_SPOC", "DECISION_MAKER", "linkedin.com/in/ethan"));

        contact.RelationshipCode.ShouldBe("DELIVERY_SPOC");
        contact.StakeholderRoleCode.ShouldBe("DECISION_MAKER");
        contact.Salutation.ShouldBe("Mr.");

        contact.SetActive(false);
        contact.IsActive.ShouldBeFalse();
    }

    [Fact]
    public void A_partner_has_valid_terms_and_contact_email()
    {
        PartnerProfile Profile(int terms, string? email) => new("Keystone", null, "usd", terms, null, "Raleigh", "NC", "USA", "Paul", email, null);

        Should.Throw<DomainRuleException>(() => Partner.Create("KST", Profile(500, null))).ErrorCode.ShouldBe("PARTNER_PAYMENT_TERMS");
        Should.Throw<DomainRuleException>(() => Partner.Create("KST", Profile(30, "not-an-email"))).ErrorCode.ShouldBe("PARTNER_EMAIL_INVALID");

        Partner partner = Partner.Create(" kst ", Profile(20, "paul@keystone.example"));
        partner.Code.ShouldBe("KST");
        partner.Currency.ShouldBe("USD");
        partner.PaymentTermDays.ShouldBe(20);
    }

    [Fact]
    public void A_project_keeps_its_classification_codes_tidy()
    {
        ProjectEntity project = ProjectEntity.Create("P", new ProjectProfile(
            "Wealth portal", ProjectType.Implementation, "DELIVERY", null, null, null, null, null, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), null,
            WorkPriority.Medium, ProjectBillingType.TimeAndMaterial, "USD", null, null, null, null, null, null, Confidentiality.Internal, DeliveryMethodology.Agile), ProjectStage.Planning);

        project.Classify(new ProjectClassification(["java", "PYTHON", "java", " "], null, ["INDUSTRY_INSURANCE"], "implementation", null, null, null, null));

        ProjectEntity.SplitCodes(project.TechStackCodes).ShouldBe(["JAVA", "PYTHON"]);
        project.SubTechStackCodes.ShouldBeNull();
        project.ServiceTypeCode.ShouldBe("IMPLEMENTATION");
        ProjectEntity.SplitCodes(project.OfferingCodes).ShouldBe(["INDUSTRY_INSURANCE"]);
    }
}

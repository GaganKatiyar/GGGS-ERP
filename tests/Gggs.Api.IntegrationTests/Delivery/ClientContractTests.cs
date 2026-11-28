using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.Modules.Contract.Application;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class ClientContractTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_B2B_customer_is_billed_through_a_partner_and_keeps_the_contacts_on_its_form()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string partnerCode = CoreHrApi.Unique("PT");
        JsonElement[] partners = [.. (await OkAsync(await admin.PostAsJsonAsync("/api/v1/clients/partners", new
        {
            Code = partnerCode, Name = "Keystone " + partnerCode, Currency = "USD", PaymentTermDays = 20, City = "Raleigh", Country = "USA",
            ContactName = "Paul Mercer", ContactEmail = "paul@keystone.example",
        }, Ct))).EnumerateArray()];
        Guid partnerId = partners.Single(row => row.GetProperty("code").GetString() == partnerCode).GetProperty("id").GetGuid();

        HttpResponseMessage samePartnerCode = await admin.PostAsJsonAsync("/api/v1/clients/partners", new { Code = partnerCode, Name = "Again", Currency = "USD", PaymentTermDays = 30 }, Ct);
        (await CoreHrApi.ErrorCodeAsync(samePartnerCode)).ShouldBe("PARTNER_CODE_IN_USE");

        object Customer(string billing, Guid? partner, object[] contacts) => new
        {
            Code = CoreHrApi.Unique("CU"),
            Name = "Bluestone " + CoreHrApi.Unique("N"),
            IndustryCode = "INSURANCE",
            CountryCode = "US",
            City = "Bridgetown",
            Address = "Warrens Business Park",
            PostalCode = "BB22026",
            Website = "bluestone.example",
            Status = "Active",
            Commercial = new
            {
                GeographyCode = "CARIBBEAN", LeadSourceCode = "PARTNER_NETWORK", LeadProcessingCode = "P1_P2", CustomerSince = "2023-09-14",
                NewsletterOptOut = false, Billing = billing, PartnerId = partner, Currency = "USD", PaymentTermDays = 30,
            },
            Contacts = contacts,
        };
        object[] twoContacts =
        [
            new { Name = "Nadia Clarke", Designation = "CIO", Email = "nadia@bluestone.example", Salutation = "Ms.", RelationshipCode = "DELIVERY_SPOC", StakeholderRoleCode = "DECISION_MAKER" },
            new { Name = "Owen Blake", Designation = "Finance Controller", Email = "owen@bluestone.example", Salutation = "Mr.", RelationshipCode = "ACCOUNTING_SPOC" },
        ];

        HttpResponseMessage noPartner = await admin.PostAsJsonAsync("/api/v1/clients", Customer("Partner", null, twoContacts), Ct);
        (await CoreHrApi.ErrorCodeAsync(noPartner)).ShouldBe("CLIENT_PARTNER_REQUIRED");

        JsonElement created = await OkAsync(await admin.PostAsJsonAsync("/api/v1/clients", Customer("Partner", partnerId, twoContacts), Ct), HttpStatusCode.Created);
        JsonElement customer = created.GetProperty("client");
        Guid customerId = customer.GetProperty("id").GetGuid();
        customer.GetProperty("billing").GetString().ShouldBe("Partner");
        customer.GetProperty("partnerName").GetString().ShouldBe("Keystone " + partnerCode);
        customer.GetProperty("geographyName").GetString().ShouldBe("Caribbean");
        customer.GetProperty("industryName").GetString().ShouldBe("Insurance");
        customer.GetProperty("customerSince").GetString().ShouldBe("2023-09-14");
        customer.GetProperty("hasDeliveryContact").GetBoolean().ShouldBeTrue();
        created.GetProperty("contacts").GetArrayLength().ShouldBe(2);
        created.GetProperty("contacts").EnumerateArray().Count(contact => contact.GetProperty("isPrimary").GetBoolean()).ShouldBe(1);

        JsonElement listed = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/clients?partnerId={partnerId}&billing=Partner", Ct);
        listed.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ShouldBe([customerId]);

        // The form sends the contacts it shows: Owen stays (edited), Nadia goes, Grace is new.
        JsonElement owen = created.GetProperty("contacts").EnumerateArray().Single(contact => contact.GetProperty("name").GetString() == "Owen Blake");
        object update = Customer("Partner", partnerId,
        [
            new { Id = owen.GetProperty("id").GetGuid(), Name = "Owen Blake", Designation = "CFO", Email = "owen@bluestone.example", RelationshipCode = "ACCOUNTING_SPOC" },
            new { Name = "Grace Hall", Designation = "Product Owner", Email = "grace@bluestone.example", RelationshipCode = "DELIVERY_SPOC", IsPrimary = true, IsActive = false },
        ]);
        JsonElement updated = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/clients/{customerId}", update, Ct));
        JsonElement[] contactsNow = [.. updated.GetProperty("contacts").EnumerateArray()];
        contactsNow.Select(contact => contact.GetProperty("name").GetString()).Order().ShouldBe(["Grace Hall", "Owen Blake"]);
        contactsNow.Single(contact => contact.GetProperty("name").GetString() == "Owen Blake").GetProperty("designation").GetString().ShouldBe("CFO");
        contactsNow.Single(contact => contact.GetProperty("isPrimary").GetBoolean()).GetProperty("name").GetString().ShouldBe("Grace Hall");
        updated.GetProperty("client").GetProperty("hasDeliveryContact").GetBoolean().ShouldBeFalse("Grace is the only delivery contact and she is inactive");

        // A partner that still bills an active customer cannot be switched off.
        HttpResponseMessage offWithCustomers = await admin.PutAsJsonAsync($"/api/v1/clients/partners/{partnerId}", new
        {
            Code = partnerCode, Name = "Keystone " + partnerCode, Currency = "USD", PaymentTermDays = 20, IsActive = false,
        }, Ct);
        (await CoreHrApi.ErrorCodeAsync(offWithCustomers)).ShouldBe("PARTNER_HAS_CUSTOMERS");
        JsonElement partnerRow = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/clients/partners", Ct)).EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == partnerId);
        partnerRow.GetProperty("activeCustomers").GetInt32().ShouldBe(1);

        // A project for the customer, classified from the company's lists, with a generated code.
        var projectBody = new
        {
            Code = "",
            Name = "Broker portal " + CoreHrApi.Unique("N"),
            Type = "Implementation",
            Category = "DELIVERY",
            ClientId = customerId,
            StartDate = Iso(Today.AddDays(-10)),
            EndDate = Iso(Today.AddDays(120)),
            Priority = "Medium",
            BillingType = "Milestone",
            Currency = "USD",
            Confidentiality = "Internal",
            Methodology = "Agile",
            Classification = new
            {
                TechStackCodes = new[] { "JAVA", "QA_TESTING_INSURANCE" },
                OfferingCodes = new[] { "INDUSTRY_INSURANCE" },
                ServiceTypeCode = "IMPLEMENTATION",
                AlignmentCodes = new[] { "BROKEREDGE_CARIB" },
            },
        };
        JsonElement project = await CreateProjectAsync(admin, projectBody);
        project.GetProperty("code").GetString()!.ShouldStartWith("PRJ");
        project.GetProperty("techStackCodes").EnumerateArray().Select(code => code.GetString()).ShouldBe(["JAVA", "QA_TESTING_INSURANCE"]);
        project.GetProperty("serviceTypeCode").GetString().ShouldBe("IMPLEMENTATION");

        HttpResponseMessage again = await admin.PostAsJsonAsync("/api/v1/projects", projectBody with { }, Ct);
        again.StatusCode.ShouldBe(HttpStatusCode.Created, "the same body again gets the next code");
        HttpResponseMessage unknownStack = await admin.PostAsJsonAsync("/api/v1/projects", new
        {
            projectBody.Name, projectBody.Type, projectBody.Category, projectBody.ClientId, projectBody.StartDate, projectBody.EndDate, projectBody.Priority,
            projectBody.BillingType, projectBody.Currency, projectBody.Confidentiality, projectBody.Methodology,
            Classification = new { TechStackCodes = new[] { "COBOL_ON_MARS" } },
        }, Ct);
        (await CoreHrApi.ErrorCodeAsync(unknownStack)).ShouldBe("PROJECT_CLASSIFICATION_INVALID");
    }

    [Fact]
    public async Task AClient_KeepsExactlyOnePrimaryContact()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        JsonElement created = await ClientAsync(admin);
        Guid clientId = created.GetProperty("client").GetProperty("id").GetGuid();
        created.GetProperty("client").GetProperty("primaryContactName").GetString().ShouldBe("Asha Rao");
        created.GetProperty("client").GetProperty("industryName").GetString().ShouldNotBeNullOrEmpty();

        JsonElement second = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/clients/{clientId}/contacts", new { Name = "Ravi Iyer", Email = "ravi@client.example", IsPrimary = true }, Ct));
        second.GetProperty("isPrimary").GetBoolean().ShouldBeTrue();

        JsonElement detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/clients/{clientId}", Ct);
        JsonElement[] contacts = [.. detail.GetProperty("contacts").EnumerateArray()];
        contacts.Count(contact => contact.GetProperty("isPrimary").GetBoolean()).ShouldBe(1);
        detail.GetProperty("client").GetProperty("primaryContactName").GetString().ShouldBe("Ravi Iyer");

        // Removing the primary hands the role to whoever remains.
        await OkAsync(await admin.DeleteAsync($"/api/v1/clients/{clientId}/contacts/{second.GetProperty("id").GetGuid()}", Ct), HttpStatusCode.NoContent);
        detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/clients/{clientId}", Ct);
        detail.GetProperty("client").GetProperty("primaryContactName").GetString().ShouldBe("Asha Rao");

        HttpResponseMessage duplicate = await admin.PostAsJsonAsync("/api/v1/clients", new { Code = created.GetProperty("client").GetProperty("code").GetString(), Name = "Again" }, Ct);
        (await CoreHrApi.ErrorCodeAsync(duplicate)).ShouldBe("CLIENT_CODE_IN_USE");

        HttpResponseMessage badIndustry = await admin.PostAsJsonAsync("/api/v1/clients", new { Code = CoreHrApi.Unique("CL"), Name = "Odd", IndustryCode = "NOT_AN_INDUSTRY" }, Ct);
        (await CoreHrApi.ErrorCodeAsync(badIndustry)).ShouldBe("CLIENT_DOMAIN_INVALID");

        JsonElement listed = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/clients/contacts?clientId={clientId}", Ct);
        listed.GetProperty("items").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task AContract_IsDraftedActivatedAmendedAndTerminated()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid clientId = (await ClientAsync(admin)).GetProperty("client").GetProperty("id").GetGuid();

        JsonElement msa = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/contracts", Contract(clientId), Ct), HttpStatusCode.Created)).GetProperty("contract");
        msa.GetProperty("number").GetString()!.ShouldStartWith("CTR-");
        msa.GetProperty("status").GetString().ShouldBe("Draft");
        Guid msaId = msa.GetProperty("id").GetGuid();

        JsonElement sow = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/contracts", Contract(clientId, "Sow", msaId, end: Today.AddDays(90)), Ct), HttpStatusCode.Created)).GetProperty("contract");
        sow.GetProperty("parentNumber").GetString().ShouldBe(msa.GetProperty("number").GetString());

        HttpResponseMessage nested = await admin.PostAsJsonAsync("/api/v1/contracts", Contract(clientId, "Sow", sow.GetProperty("id").GetGuid()), Ct);
        (await CoreHrApi.ErrorCodeAsync(nested)).ShouldBe("CONTRACT_PARENT");

        JsonElement detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/contracts/{msaId}", Ct);
        detail.GetProperty("children").GetArrayLength().ShouldBe(1);

        // No activation workflow defined for this tenant: activating takes effect at once.
        JsonElement activated = await OkAsync(await admin.PostAsync($"/api/v1/contracts/{msaId}/activate", null, Ct));
        activated.GetProperty("status").GetString().ShouldBe("Active");

        HttpResponseMessage currency = await admin.PutAsJsonAsync($"/api/v1/contracts/{msaId}", Contract(clientId, currency: "USD"), Ct);
        (await CoreHrApi.ErrorCodeAsync(currency)).ShouldBe("CONTRACT_SIGNED_TERMS");

        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/contracts/{msaId}/terminate", new { On = Iso(Today), Reason = "Client wound down the programme" }, Ct), HttpStatusCode.NoContent);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/contracts/{msaId}", Ct)).GetProperty("contract").GetProperty("status").GetString().ShouldBe("Terminated");

        Guid inactive = (await ClientAsync(admin, status: "Inactive")).GetProperty("client").GetProperty("id").GetGuid();
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync("/api/v1/contracts", Contract(inactive), Ct))).ShouldBe("CONTRACT_CLIENT_INACTIVE");
    }

    [Fact]
    public async Task TheDailySweep_ExpiresEndedContracts_AndRemindsOwnersOnce()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        Guid clientId = (await ClientAsync(admin)).GetProperty("client").GetProperty("id").GetGuid();

        // Activated after its end date has passed: it lands straight in Expired.
        Guid ended = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/contracts", Contract(clientId, "PurchaseOrder", start: Today.AddDays(-60), end: Today.AddDays(-1)), Ct), HttpStatusCode.Created))
            .GetProperty("contract").GetProperty("id").GetGuid();
        (await OkAsync(await admin.PostAsync($"/api/v1/contracts/{ended}/activate", null, Ct))).GetProperty("status").GetString().ShouldBe("Expired");

        Guid renewing = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/contracts", Contract(clientId, "Sla", end: Today.AddDays(10), ownerId: org.Manager), Ct), HttpStatusCode.Created))
            .GetProperty("contract").GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsync($"/api/v1/contracts/{renewing}/activate", null, Ct));

        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/contracts?renewalWithinDays=30&pageSize=200", Ct)).GetProperty("items").EnumerateArray()
            .ShouldContain(row => row.GetProperty("id").GetGuid() == renewing);

        int first = 0;
        int second = 0;
        await factory.RunAsWorkerAsync(PeopleOsApiFactory.SeededTenantId, async services => first = (await services.GetRequiredService<ContractService>().SweepAsync(Ct)).Reminded);
        await factory.RunAsWorkerAsync(PeopleOsApiFactory.SeededTenantId, async services => second = (await services.GetRequiredService<ContractService>().SweepAsync(Ct)).Reminded);

        first.ShouldBeGreaterThanOrEqualTo(1);
        second.ShouldBe(0, "a reminder goes out once per renewal date");

        using HttpClient manager = await PlatformServicesApi.PersonAsync(factory, org.Manager);
        await factory.DeliverEventsAsync();
        JsonElement inbox = await manager.GetFromJsonAsync<JsonElement>("/api/v1/notifications", Ct);
        inbox.GetProperty("items").EnumerateArray().ShouldContain(row => row.GetProperty("eventCode").GetString() == "contract.renewal-due");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>Star Reward: medals on the Wall of Fame, unboxing, the trophy cabinet and presenting awards.</summary>
[Collection(nameof(ApiCollection))]
public sealed class RewardWallTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Look(string tier = "Silver", string emblem = "Star", string trophy = "Cup", string metal = "Gold", string period = "Anytime")
        => new { Tier = tier, Emblem = emblem, Trophy = trophy, Metal = metal, Period = period };

    private static async Task<JsonElement> TypeAsync(HttpClient admin, string kind, int points, object look)
    {
        string code = "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        JsonElement types = await OkAsync(await admin.PostAsJsonAsync(
            "/api/v1/rewards/types",
            new { Code = code, Name = "Test " + code, Description = "For the test", Kind = kind, Points = points, RequiresApproval = false, CashAmount = (decimal?)null, IsActive = true, Look = look },
            Ct));
        return types.EnumerateArray().Single(type => type.GetProperty("code").GetString() == code);
    }

    private static IEnumerable<Guid> Ids(JsonElement list) => list.EnumerateArray().Select(item => item.GetProperty("id").GetGuid());

    [Fact]
    public async Task A_peer_medal_lands_on_the_wall_sealed_and_fills_the_cabinet_once_unboxed()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        JsonElement peer = await TypeAsync(admin, "Peer", 10, Look("Gold", "Heart"));
        JsonElement manager = await TypeAsync(admin, "Manager", 20, Look("Platinum", "Star"));
        using HttpClient giver = await factory.CreateScopedUserClientAsync(Email("giver"), org.Requester, (Permissions.Self.RewardView, DataScope.Own), (Permissions.Self.RecognitionGive, DataScope.Own));
        using HttpClient recipient = await factory.CreateScopedUserClientAsync(Email("recipient"), org.Manager, (Permissions.Self.RewardView, DataScope.Own));

        // Manager medals are for one's own team, and the requester's manager is not in it.
        JsonElement options = await giver.GetFromJsonAsync<JsonElement>($"/api/v1/me/rewards/give?recipientId={org.Manager}", Ct);
        options.GetProperty("recipient").GetProperty("isMyReport").GetBoolean().ShouldBeFalse();
        JsonElement Choice(JsonElement type) => options.GetProperty("types").EnumerateArray().Single(entry => entry.GetProperty("type").GetProperty("id").GetGuid() == type.GetProperty("id").GetGuid());
        Choice(manager).GetProperty("locked").GetString().ShouldBe("Only for your own team");
        (Choice(peer).TryGetProperty("locked", out JsonElement locked) && locked.ValueKind == JsonValueKind.String).ShouldBeFalse();

        JsonElement given = await OkAsync(await giver.PostAsJsonAsync("/api/v1/rewards/recognitions", new { RecipientEmployeeId = org.Manager, TypeId = peer.GetProperty("id").GetGuid(), Message = "Unblocked the release.", IsPublic = true }, Ct));
        given.GetProperty("status").GetString().ShouldBe("Approved");
        given.GetProperty("look").GetProperty("tier").GetString().ShouldBe("Gold");
        given.GetProperty("unboxed").GetBoolean().ShouldBeFalse();
        Guid id = given.GetProperty("id").GetGuid();

        JsonElement wall = await recipient.GetFromJsonAsync<JsonElement>("/api/v1/rewards/wall", Ct);
        Ids(wall.GetProperty("medals")).ShouldContain(id);
        Ids(wall.GetProperty("awards")).ShouldNotContain(id);

        // It arrives sealed; only the recipient opens it, once.
        Ids(await recipient.GetFromJsonAsync<JsonElement>("/api/v1/me/rewards/sealed", Ct)).ShouldContain(id);
        (await giver.PostAsJsonAsync($"/api/v1/me/rewards/recognitions/{id}/unbox", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await OkAsync(await recipient.PostAsJsonAsync($"/api/v1/me/rewards/recognitions/{id}/unbox", new { }, Ct))).GetProperty("unboxed").GetBoolean().ShouldBeTrue();
        Ids(await recipient.GetFromJsonAsync<JsonElement>("/api/v1/me/rewards/sealed", Ct)).ShouldNotContain(id);

        JsonElement cabinet = await recipient.GetFromJsonAsync<JsonElement>("/api/v1/me/rewards/cabinet", Ct);
        Ids(cabinet.GetProperty("medals")).ShouldBe([id]);
        cabinet.GetProperty("trophies").GetArrayLength().ShouldBe(0);
        JsonElement entry = cabinet.GetProperty("collection").EnumerateArray().Single(row => row.GetProperty("type").GetProperty("id").GetGuid() == peer.GetProperty("id").GetGuid());
        entry.GetProperty("count").GetInt32().ShouldBe(1);
        entry.GetProperty("firstId").GetGuid().ShouldBe(id);
        cabinet.GetProperty("pointsEarned").GetInt32().ShouldBe(10);
    }

    [Fact]
    public async Task The_programme_team_presents_an_award_which_joins_that_year_on_the_wall()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        JsonElement award = await TypeAsync(admin, "Award", 30, Look(trophy: "Crystal", metal: "BlueGlass", period: "Annual"));
        award.GetProperty("look").GetProperty("period").GetString().ShouldBe("Annual");
        JsonElement medal = await TypeAsync(admin, "Peer", 5, Look(period: "Annual"));
        medal.GetProperty("look").GetProperty("period").GetString().ShouldBe("Anytime");

        object Winner(JsonElement type, string message) => new { Winners = new[] { new { TypeId = type.GetProperty("id").GetGuid(), EmployeeId = org.Requester, Message = message } } };
        (await admin.PostAsJsonAsync("/api/v1/rewards/awards/announce", Winner(medal, "Medals are given, not presented."), Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await admin.PostAsJsonAsync("/api/v1/rewards/awards/announce", Winner(award, " "), Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        JsonElement trophy = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/rewards/awards/announce", Winner(award, "Changed how we build."), Ct))).EnumerateArray().Single();
        trophy.GetProperty("kind").GetString().ShouldBe("Award");
        trophy.GetProperty("status").GetString().ShouldBe("Approved");
        Guid id = trophy.GetProperty("id").GetGuid();
        int year = DateOnly.Parse(trophy.GetProperty("givenOn").GetString()!, System.Globalization.CultureInfo.InvariantCulture).Year;

        JsonElement wall = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/rewards/wall?year={year}", Ct);
        wall.GetProperty("year").GetInt32().ShouldBe(year);
        wall.GetProperty("years").EnumerateArray().Select(item => item.GetInt32()).ShouldContain(year);
        Ids(wall.GetProperty("awards")).ShouldContain(id);
        Ids(wall.GetProperty("medals")).ShouldNotContain(id);

        using HttpClient winner = await factory.CreateScopedUserClientAsync(Email("winner"), org.Requester, (Permissions.Self.RewardView, DataScope.Own));
        JsonElement sealedTrophy = (await winner.GetFromJsonAsync<JsonElement>("/api/v1/me/rewards/sealed", Ct)).EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id);
        sealedTrophy.GetProperty("look").GetProperty("trophy").GetString().ShouldBe("Crystal");
        (await winner.PostAsJsonAsync("/api/v1/rewards/awards/announce", Winner(award, "Me again."), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}

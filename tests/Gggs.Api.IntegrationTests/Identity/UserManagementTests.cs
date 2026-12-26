using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Identity.Application.Users;
using Gggs.Modules.Notification.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// Inviting people, changing passwords and moving roles around.
/// <para>
/// The rules that matter most here stop an organization locking itself out. An organisation with no
/// remaining administrator cannot be repaired by its own administrators, by definition - the only
/// remedy is us reaching into their database, which is exactly the access this platform is built
/// to avoid needing.
/// </para>
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class UserManagementTests(PeopleOsApiFactory factory)
{
    [Fact]
    public async Task InvitingSomeone_ReturnsATokenAndLeavesThemUnableToSignInYet()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();

        InviteResponse invite = await InviteAsync(client, "newjoiner@testco.example", "New Joiner");

        invite.InvitationToken.ShouldNotBeNullOrWhiteSpace();
        invite.ExpiresDate.ShouldBeGreaterThan(DateTime.UtcNow);

        // No password yet, so the account exists but cannot be used.
        using HttpClient anonymous = factory.CreateWebClient();
        HttpResponseMessage signIn = await anonymous.PostAsJsonAsync(
            "/bff/login",
            new { Email = "newjoiner@testco.example", Password = "anything" },
            TestContext.Current.CancellationToken);

        (await signIn.Content.ReadFromJsonAsync<SignInBody>(TestContext.Current.CancellationToken))!
            .Succeeded.ShouldBeFalse();
    }

    [Fact]
    public async Task TheInvitationEmail_GivesTheExpiryInTheOrganisationsTime_With_AM_or_PM()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();
        string address = $"{Guid.NewGuid():N}@testco.example";
        await InviteAsync(client, address, "Clock Reader");
        await factory.DeliverEventsAsync();

        string body = string.Empty;
        await factory.RunAsWorkerAsync(async provider =>
            body = (await provider.GetRequiredService<AppDbContext>().Set<EmailMessage>().AsNoTracking().SingleAsync(row => row.ToAddress == address, TestContext.Current.CancellationToken)).Body);

        // "… before 20 Nov 2026, 8:46 AM IST: http://…", never "2026-11-20 03:16:43Z".
        body.ShouldMatch(@"before \d{1,2} [A-Z][a-z]{2} \d{4}, \d{1,2}:\d{2} (AM|PM) [A-Z]");
        body.ShouldNotMatch(@"\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}Z");
    }

    [Fact]
    public async Task CompletingAnInvitation_LetsThePersonSignIn()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();
        InviteResponse invite = await InviteAsync(client, "completes@testco.example", "Completes Invite");

        using HttpClient anonymous = factory.CreateWebClient();

        HttpResponseMessage completion = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/complete-invitation",
            new { invite.UserId, Token = invite.InvitationToken, NewPassword = "a good long passphrase" },
            TestContext.Current.CancellationToken);

        completion.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        HttpResponseMessage signIn = await anonymous.PostAsJsonAsync(
            "/bff/login",
            new { Email = "completes@testco.example", Password = "a good long passphrase" },
            TestContext.Current.CancellationToken);

        (await signIn.Content.ReadFromJsonAsync<SignInBody>(TestContext.Current.CancellationToken))!
            .Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task AnInvitationTokenCannotBeUsedTwice()
    {
        // A link that still works after the account is live is a standing way in for anyone who
        // saw the email - including whoever the invitation was forwarded to.
        using HttpClient client = await factory.CreateAdminClientAsync();
        InviteResponse invite = await InviteAsync(client, "reuse@testco.example", "Reuse Probe");

        using HttpClient anonymous = factory.CreateWebClient();
        object body = new { invite.UserId, Token = invite.InvitationToken, NewPassword = "a good long passphrase" };

        await anonymous.PostAsJsonAsync("/api/v1/auth/complete-invitation", body, TestContext.Current.CancellationToken);
        HttpResponseMessage second = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/complete-invitation", body, TestContext.Current.CancellationToken);

        second.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
    }

    [Fact]
    public async Task AWrongInvitationTokenIsRefused()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();
        InviteResponse invite = await InviteAsync(client, "wrongtoken@testco.example", "Wrong Token");

        using HttpClient anonymous = factory.CreateWebClient();

        HttpResponseMessage response = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/complete-invitation",
            new { invite.UserId, Token = "not-the-token", NewPassword = "a good long passphrase" },
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
    }

    [Fact]
    public async Task APasswordThatBreachesThePolicyIsRefused()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();
        InviteResponse invite = await InviteAsync(client, "shortpw@testco.example", "Short Password");

        using HttpClient anonymous = factory.CreateWebClient();

        HttpResponseMessage response = await anonymous.PostAsJsonAsync(
            "/api/v1/auth/complete-invitation",
            new { invite.UserId, Token = invite.InvitationToken, NewPassword = "short" },
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("PASSWORD_REJECTED");
    }

    [Fact]
    public async Task InvitingTheSameAddressTwiceIsRefused()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();
        await InviteAsync(client, "duplicate@testco.example", "First");

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/users/invite",
            new { Email = "duplicate@testco.example", DisplayName = "Second", RoleIds = Array.Empty<Guid>() },
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
    }

    [Fact]
    public async Task AnAdministratorCannotDisableTheirOwnAccount()
    {
        // Doing so would leave them unable to undo it, and is almost always a misclick.
        using HttpClient client = await factory.CreateAdminClientAsync();

        HttpResponseMessage response = await client.PostAsync(
            $"/api/v1/users/{PeopleOsApiFactory.AdminUserId}/disable",
            content: null,
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("CANNOT_DISABLE_SELF");
    }

    [Fact]
    public async Task DeletingAUser_SignsThemOut_LeavesTheList_AndFreesTheEmail()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string password = "a scoped test passphrase";
        string email = $"{Guid.NewGuid():N}@delete.example";
        using HttpClient theirs = await factory.CreateScopedUserClientAsync(email, null, (Permissions.Notification.InboxView, DataScope.Own));
        using HttpClient admin = await factory.CreateAdminClientAsync();
        async Task<JsonElement[]> FindAsync()
            => [.. (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/users?search={email}", ct)).GetProperty("items").EnumerateArray()];
        Guid id = (await FindAsync()).ShouldHaveSingleItem().GetProperty("id").GetGuid();

        (await theirs.DeleteAsync($"/api/v1/users/{id}", ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, "deleting accounts needs the manage users permission");
        (await admin.DeleteAsync($"/api/v1/users/{id}", ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await FindAsync()).ShouldBeEmpty();
        (await theirs.GetAsync("/api/v1/me/notification-preferences", ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await admin.DeleteAsync($"/api/v1/users/{id}", ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await Should.ThrowAsync<Exception>(() => factory.CreateSignedInClientAsync(email, password));
        (await InviteAsync(admin, email, "Back Again")).UserId.ShouldNotBe(id);
    }

    [Fact]
    public async Task AnAdministratorCannotDeleteTheirOwnAccount()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();
        HttpResponseMessage response = await client.DeleteAsync($"/api/v1/users/{PeopleOsApiFactory.AdminUserId}", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("CANNOT_DELETE_SELF");
    }

    [Fact]
    public async Task ChangingYourOwnPassword_RequiresTheCurrentOne()
    {
        // Otherwise anyone at an unlocked laptop can take the account over and lock the owner out.
        using HttpClient client = await factory.CreateAdminClientAsync();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/users/me/password",
            new { CurrentPassword = "not-the-current-one", NewPassword = "another good passphrase" },
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ChangingYourOwnPassword_KeepsThisBrowser_AndSignsOutTheOthers()
    {
        // Often done because someone else may have the password, so their session must not survive it.
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string oldPassword = "a scoped test passphrase";
        const string newPassword = "another good passphrase nine";
        string email = $"{Guid.NewGuid():N}@change.example";
        using HttpClient here = await factory.CreateScopedUserClientAsync(email, null, (Permissions.Notification.InboxView, DataScope.Own));
        using HttpClient elsewhere = await factory.CreateSignedInClientAsync(email, oldPassword);

        HttpResponseMessage wrong = await elsewhere.PostAsJsonAsync("/api/v1/users/me/password", new { CurrentPassword = "not-the-current-one", NewPassword = newPassword }, ct);
        wrong.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await here.GetAsync("/api/v1/me/notification-preferences", ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "a refused change ends nothing");

        HttpResponseMessage changed = await here.PostAsJsonAsync("/api/v1/users/me/password", new { CurrentPassword = oldPassword, NewPassword = newPassword }, ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await elsewhere.GetAsync("/api/v1/me/notification-preferences", ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            (await here.GetAsync("/api/v1/me/notification-preferences", ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "the browser that made the change stays signed in");
        }

        using HttpClient fresh = await factory.CreateSignedInClientAsync(email, newPassword);
        (await fresh.GetAsync("/api/v1/me/notification-preferences", ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ListingUsersNeverExposesCredentialMaterial()
    {
        // A list endpoint is exactly where a hash or a token would end up in a log or a cache.
        using HttpClient client = await factory.CreateAdminClientAsync();

        string body = await client.GetStringAsync("/api/v1/users", TestContext.Current.CancellationToken);

        body.ShouldNotContain("passwordHash", Case.Insensitive);
        body.ShouldNotContain("securityStamp", Case.Insensitive);
        body.ShouldNotContain("invitationToken", Case.Insensitive);
    }

    [Fact]
    public async Task TheRoleEditorNeverOffersPlatformPermissions()
    {
        // An organisation's administrator must not even be shown the permission that lists our customers.
        using HttpClient client = await factory.CreateAdminClientAsync();

        string body = await client.GetStringAsync("/api/v1/permissions", TestContext.Current.CancellationToken);

        body.ShouldContain(Permissions.Employee.View);
        body.ShouldNotContain(Permissions.Platform.TenantManage);
    }

    [Fact]
    public async Task ARoleCannotBeGrantedAPermissionThePlatformDoesNotDefine()
    {
        using HttpClient client = await factory.CreateAdminClientAsync();

        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/v1/roles",
            new { Name = $"Typo Probe {Guid.CreateVersion7():N}", Description = "probe" },
            TestContext.Current.CancellationToken);

        RoleBody role = (await created.Content.ReadFromJsonAsync<RoleBody>(TestContext.Current.CancellationToken))!;

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/v1/roles/{role.Id}/permissions",
            new { PermissionCode = "leave.request.approv", Scope = "Tenant" },
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);

        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("PERMISSION_UNKNOWN");
    }

    [Fact]
    public async Task InvitingSomeone_WithRoles_IsForWhoeverManagesAccounts()
    {
        // HR invites people but does not decide what an account may do: choosing the roles would let them invite
        // an administrator, and the invitation is completed by whoever holds its link.
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid administrator = (await admin.GetFromJsonAsync<RoleBody[]>("/api/v1/roles", TestContext.Current.CancellationToken))!
            .First(role => role.Name == "Tenant Administrator").Id;
        using HttpClient hr = await factory.CreateScopedUserClientAsync(
            $"{Guid.NewGuid():N}@testco.example", null, (Permissions.Admin.UserView, DataScope.Tenant), (Permissions.Admin.UserInvite, DataScope.Tenant));

        HttpResponseMessage refused = await InviteWithRoleAsync(hr, administrator);
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("INVITE_ROLES");

        await InviteAsync(hr, $"{Guid.NewGuid():N}@testco.example", "Invited By Hr");
        (await InviteWithRoleAsync(admin, administrator)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task TheLastAdministratorCheck_CountsOnlyPeopleWhoCanSignIn()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid administrator = (await admin.GetFromJsonAsync<RoleBody[]>("/api/v1/roles", ct))!.First(role => role.Name == "Tenant Administrator").Id;
        HttpResponseMessage invited = await InviteWithRoleAsync(admin, administrator);
        Guid pending = (await invited.Content.ReadFromJsonAsync<InviteResponse>(ct))!.UserId;

        await factory.RunAsWorkerAsync(async provider =>
        {
            IRoleRepository roles = provider.GetRequiredService<IRoleRepository>();
            (await roles.GetUserIdsWithPermissionAsync(Permissions.Admin.UserManage, ct)).ShouldContain(pending);
            IReadOnlyList<Guid> people = await roles.GetActivePeopleWithPermissionAsync(Permissions.Admin.UserManage, ct);
            people.ShouldContain(PeopleOsApiFactory.AdminUserId);
            people.ShouldNotContain(pending, "an invitation nobody answered cannot let the organisation back in");
        });
    }

    private static Task<HttpResponseMessage> InviteWithRoleAsync(HttpClient client, Guid roleId)
        => client.PostAsJsonAsync(
            "/api/v1/users/invite",
            new { Email = $"{Guid.NewGuid():N}@testco.example", DisplayName = "Invited Person", RoleIds = new[] { roleId } },
            TestContext.Current.CancellationToken);

    private async Task<InviteResponse> InviteAsync(HttpClient client, string email, string displayName)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/users/invite",
            new { Email = email, DisplayName = displayName, RoleIds = Array.Empty<Guid>() },
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<InviteResponse>(TestContext.Current.CancellationToken))!;
    }

    private sealed record InviteResponse(Guid UserId, string InvitationToken, DateTime ExpiresDate);

    private sealed record SignInBody(bool Succeeded, string? ErrorCode);

    private sealed record RoleBody(Guid Id, string Name);
}

using System.Net;
using System.Net.Http.Json;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Identity.Application.Authentication;
using Gggs.Modules.Identity.Application.Provisioning;
using Gggs.Modules.Identity.Application.Users;
using Gggs.Modules.Identity.Domain.Roles;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// What an installation gets from setup (<c>Gggs.Worker --init</c>): the template roles and its first
/// administrator, and the console's way of handing that administrator over.
/// <para>
/// Run against the real database rather than with fakes, because the parts most likely to be wrong
/// are the ones only SQL Server can show: what "already seeded" means, and the unique index on role
/// name deciding what a second run collides with.
/// </para>
/// <para>
/// The suite shares one installation, and the seeded template roles assign themselves to managers -
/// which would change what every later test's users may do. So each seeding test runs in a
/// transaction that is rolled back at the end.
/// </para>
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class IdentitySeedingTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Seeding_GivesEveryTemplateRoleAndInvitesTheAdministratorByEmail()
    {
        await InRolledBackTransactionAsync(async (scope, database) =>
        {
            IdentitySeedingResult result = await SeedingService(scope).SeedAsync("founder@example.test", Ct);

            (result.RolesCreated + result.RolesAlreadyPresent).ShouldBe(RoleTemplates.Definitions.Count);
            result.AdministratorUserId.ShouldNotBeNull();

            List<Role> roles = await database.Set<Role>().AsNoTracking()
                .Where(role => role.TemplateCode != null)
                .ToListAsync(Ct);

            roles.Select(role => role.TemplateCode)
                .ShouldBe(RoleTemplates.Definitions.Select(template => template.Code), ignoreOrder: true);

            // System roles: an organisation that deleted "Employee" would have no way to grant
            // self-service to anyone again.
            roles.ShouldAllBe(role => role.IsSystem);

            roles.Single(role => role.TemplateCode == RoleTemplates.TenantAdministratorTemplateCode)
                .Permissions.Select(permission => permission.PermissionCode)
                .ShouldContain(Permissions.Admin.RoleManage);

            User administrator = await database.Set<User>().AsNoTracking()
                .SingleAsync(user => user.Id == result.AdministratorUserId, Ct);

            administrator.Status.ShouldBe(UserStatus.Invited);

            // No password yet, but an invitation: its token is stored only as a hash, and the token
            // itself leaves on the UserInvited event, which the Notification module emails to them.
            administrator.PasswordHash.ShouldBeNull();
            administrator.InvitationTokenHash.ShouldNotBeNull();
            administrator.InvitationTokenExpiresDate.ShouldNotBeNull();

            (await database.Set<Gggs.BuildingBlocks.Messaging.OutboxMessage>().AsNoTracking()
                .AnyAsync(message => message.MessageType == "gggs.identity.user.invited", Ct))
                .ShouldBeTrue();
        });
    }

    [Fact]
    public async Task SeedingAgain_AddsNothingAndLeavesEditedPermissionsAlone()
    {
        await InRolledBackTransactionAsync(async (scope, database) =>
        {
            await SeedingService(scope).SeedAsync("first@example.test", Ct);

            // An administrator decides the Employee role should not be able to upload documents.
            Role employee = await database.Set<Role>().SingleAsync(role => role.TemplateCode == RoleTemplates.EmployeeTemplateCode, Ct);
            employee.Revoke(Permissions.Document.Upload);
            await database.SaveChangesAsync(Ct);
            database.ChangeTracker.Clear();

            IdentitySeedingResult repeat = await SeedingService(scope).SeedAsync("first@example.test", Ct);

            repeat.RolesCreated.ShouldBe(0);
            repeat.RolesAlreadyPresent.ShouldBe(RoleTemplates.Definitions.Count);

            (await database.Roles.CountAsync(role => role.TemplateCode != null, Ct)).ShouldBe(RoleTemplates.Definitions.Count);
            (await database.Users.CountAsync(user => user.Email == "first@example.test", Ct)).ShouldBe(1);

            // The point of the test: running setup again must not quietly restore a permission the
            // customer took away.
            (await database.Roles.AsNoTracking().SingleAsync(role => role.TemplateCode == RoleTemplates.EmployeeTemplateCode, Ct))
                .Permissions.Select(permission => permission.PermissionCode)
                .ShouldNotContain(Permissions.Document.Upload);
        });
    }

    [Fact]
    public async Task InvitingAnEmployee_WithNoRoles_GivesThemTheEmployeeRole()
    {
        await InRolledBackTransactionAsync(async (scope, database) =>
        {
            await SeedingService(scope).SeedAsync("owner@example.test", Ct);
            UserManagementService accounts = scope.ServiceProvider.GetRequiredService<UserManagementService>();

            InviteUserResult hire = await accounts.InviteAsync("hire@example.test", "New Hire", UserType.TenantUser, Guid.NewGuid(), [], Ct);
            InviteUserResult outsider = await accounts.InviteAsync("outsider@example.test", "Not An Employee", UserType.TenantUser, null, [], Ct);

            Role employee = await database.Set<Role>().AsNoTracking().SingleAsync(role => role.TemplateCode == RoleTemplates.EmployeeTemplateCode, Ct);
            (await database.Set<UserRole>().AsNoTracking().Where(grant => grant.UserId == hire.UserId).Select(grant => grant.RoleId).ToListAsync(Ct))
                .ShouldBe([employee.Id]);
            (await database.Set<UserRole>().AsNoTracking().AnyAsync(grant => grant.UserId == outsider.UserId, Ct))
                .ShouldBeFalse("only an employee's login gets the role");
        });
    }

    [Fact]
    public async Task BootstrapInvitation_LetsTheFirstAdministratorSetAPasswordAndSignIn()
    {
        string email = $"opener-{Guid.NewGuid():N}@testco.example";
        Guid administratorId = await InvitedAdministratorAsync(email);

        AdministratorInvitation invitation;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            invitation = await BootstrapService(scope).IssueAdministratorInvitationAsync(email, Ct);
        }

        invitation.UserId.ShouldBe(administratorId);
        invitation.InvitationToken.ShouldNotBeNullOrWhiteSpace();

        using HttpClient client = factory.CreateWebClient();

        HttpResponseMessage completion = await client.PostAsJsonAsync(
            "/api/v1/auth/complete-invitation",
            new { invitation.UserId, Token = invitation.InvitationToken, NewPassword = "the first administrator passphrase" },
            Ct);

        completion.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        HttpResponseMessage signIn = await client.PostAsJsonAsync(
            "/bff/login",
            new { Email = email, Password = "the first administrator passphrase" },
            Ct);

        signIn.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BootstrapInvitation_IsRefusedOnceTheAccountHasBeenUsed()
    {
        await InRolledBackTransactionAsync(async (scope, database) =>
        {
            await SeedingService(scope).SeedAsync("used@example.test", Ct);

            AdministratorBootstrapService bootstrap = BootstrapService(scope);
            AdministratorInvitation first = await bootstrap.IssueAdministratorInvitationAsync("used@example.test", Ct);

            User administrator = await database.Set<User>().SingleAsync(user => user.Id == first.UserId, Ct);
            administrator.CompleteInvitation(scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash("a chosen passphrase"), DateTime.UtcNow);
            await database.SaveChangesAsync(Ct);

            // Once the customer holds the account, platform staff can no longer mint a way into it.
            DomainRuleException refused = await Should.ThrowAsync<DomainRuleException>(
                () => bootstrap.IssueAdministratorInvitationAsync("used@example.test", Ct));

            refused.ErrorCode.ShouldBe("BOOTSTRAP_NOT_AVAILABLE");
        });
    }

    [Fact]
    public async Task BootstrapInvitation_IsRefusedForSomeoneWhoIsNotTheAdministrator()
    {
        await InRolledBackTransactionAsync(async (scope, database) =>
        {
            await SeedingService(scope).SeedAsync("boss@example.test", Ct);

            // An ordinary invited user: invited, no password, but no administrator role.
            database.Set<User>().Add(User.Invite("someone@example.test", "Someone", UserType.TenantUser, null, DateTime.UtcNow));
            await database.SaveChangesAsync(Ct);

            DomainRuleException refused = await Should.ThrowAsync<DomainRuleException>(
                () => BootstrapService(scope).IssueAdministratorInvitationAsync("someone@example.test", Ct));

            refused.ErrorCode.ShouldBe("BOOTSTRAP_NOT_AVAILABLE");
        });
    }

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction that is rolled back, inside the execution strategy
    /// (which refuses a transaction opened outside it).
    /// </summary>
    private async Task InRolledBackTransactionAsync(Func<IServiceScope, AppDbContext, Task> work)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IExecutionStrategy strategy = database.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await database.Database.BeginTransactionAsync(Ct);
            await work(scope, database);
            await transaction.RollbackAsync(Ct);
        });
    }

    /// <summary>An invited account holding the fixture's administrator role, as setup leaves one.</summary>
    private async Task<Guid> InvitedAdministratorAsync(string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext database = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Role administratorRole = await database.Set<Role>().AsNoTracking()
            .FirstAsync(role => role.TemplateCode == RoleTemplates.TenantAdministratorTemplateCode, Ct);

        User user = User.Invite(email, "Opener", UserType.TenantUser, null, DateTime.UtcNow);
        database.Set<User>().Add(user);
        database.Set<UserRole>().Add(UserRole.Grant(user.Id, administratorRole.Id, DateOnly.FromDateTime(DateTime.UtcNow)));
        await database.SaveChangesAsync(Ct);
        return user.Id;
    }

    /// <summary>
    /// Built by hand rather than resolved: seeding runs in the worker process, so the API host does
    /// not register it. Its dependencies are the host's real ones.
    /// </summary>
    private static IdentitySeedingService SeedingService(IServiceScope scope) => new(
        scope.ServiceProvider.GetRequiredService<IRoleRepository>(),
        scope.ServiceProvider.GetRequiredService<IUserRepository>(),
        scope.ServiceProvider.GetRequiredService<IInvitationTokenGenerator>(),
        scope.ServiceProvider.GetRequiredService<Gggs.BuildingBlocks.Messaging.IIntegrationEventPublisher>(),
        scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
        TimeProvider.System,
        NullLogger<IdentitySeedingService>.Instance);

    private static AdministratorBootstrapService BootstrapService(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<AdministratorBootstrapService>();
}

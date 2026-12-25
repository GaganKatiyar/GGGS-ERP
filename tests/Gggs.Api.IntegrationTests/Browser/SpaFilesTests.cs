using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// A release holds the built SPA in <c>wwwroot</c>, served by the API itself (infra/iis/Publish-Release.ps1).
/// Development and the other tests have no such folder, so only this covers what a customer's site does.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class SpaFilesTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_sign_in_page_gets_its_scripts_and_styles_before_anyone_has_signed_in()
    {
        string root = Directory.CreateTempSubdirectory("gggs-spa-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "<html>the app</html>", Ct);
            await File.WriteAllTextAsync(Path.Combine(root, "main.js"), "1;", Ct);
            await File.WriteAllTextAsync(Path.Combine(root, "styles.css"), "a{}", Ct);

            await using WebApplicationFactory<Program> release = factory.WithWebHostBuilder(builder => builder.UseWebRoot(root));
            using HttpClient visitor = release.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost/"), HandleCookies = false });

            foreach ((string path, string type) in new[] { ("/", "text/html"), ("/main.js", "text/javascript"), ("/styles.css", "text/css"), ("/employees/123", "text/html") })
            {
                HttpResponseMessage response = await visitor.GetAsync(path, Ct);
                response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
                response.Content.Headers.ContentType!.MediaType.ShouldBe(type, path);
                response.Headers.Contains("Content-Security-Policy").ShouldBeTrue(path);
            }

            (await visitor.GetAsync("/api/v1/employees", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

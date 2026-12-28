using System.Net;
using Snapstagram.Models;
using Snapstagram.Tests.Helpers;
using Xunit;

namespace Snapstagram.Tests.Integration;

public class AuthAndAuthorizationTests : IClassFixture<SnapstagramWebApplicationFactory>
{
    private readonly SnapstagramWebApplicationFactory _factory;

    public AuthAndAuthorizationTests(SnapstagramWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetRoot_RedirectsToLogin_WhenUnauthenticated()
    {
        using var client = _factory.CreateNoRedirectClient();

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/Login", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task GetRoot_RedirectsToFeed_WhenAuthenticated()
    {
        using var client = _factory.CreateAuthenticatedClient("admin-id", "admin@snapstagram.com", UserRoles.Administrator);

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Feed", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("/Feed")]
    [InlineData("/Admin/ContentModeration")]
    [InlineData("/Admin/UserManagement")]
    [InlineData("/Notification/GetCount")]
    [InlineData("/Chat/StartConversation?userId=admin-id")]
    public async Task ProtectedPagesAndMvcRoutes_RedirectToLogin_WhenUnauthenticated(string path)
    {
        using var client = _factory.CreateNoRedirectClient();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Login", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProtectedApiController_Returns401Unauthorized_WhenUnauthenticated()
    {
        using var client = _factory.CreateNoRedirectClient();

        var response = await client.PostAsync("/api/albumphotos/1/like", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/Admin/ContentModeration")]
    [InlineData("/Admin/UserManagement")]
    public async Task AdminPages_Return403Forbidden_ForRegularUsers(string path)
    {
        using var client = _factory.CreateAuthenticatedClient("regular-user", "regular@test.local", UserRoles.RegisteredUser);

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/Admin/ContentModeration")]
    [InlineData("/Admin/UserManagement")]
    public async Task AdminPages_Return200Ok_ForAdministrators(string path)
    {
        using var client = _factory.CreateAuthenticatedClient("admin-id", "admin@snapstagram.com", UserRoles.Administrator);

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

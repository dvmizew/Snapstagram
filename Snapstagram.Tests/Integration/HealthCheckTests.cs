using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Snapstagram.Data;
using Snapstagram.Tests.Helpers;
using Xunit;

namespace Snapstagram.Tests.Integration;

public class HealthCheckTests : IClassFixture<SnapstagramWebApplicationFactory>
{
    private readonly SnapstagramWebApplicationFactory _factory;

    public HealthCheckTests(SnapstagramWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetHealth_Returns200Healthy_WithDatabaseCheck()
    {
        using var client = _factory.CreateNoRedirectClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Healthy", doc.RootElement.GetProperty("checks").GetProperty("database").GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetHealth_Returns503_WhenHealthStatusIsDegraded()
    {
        await using var degradedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddHealthChecks()
                    .AddCheck("simulated-degraded", () => HealthCheckResult.Degraded("Slow dependency"));
            });
        });

        using var client = degradedFactory.CreateClient();
        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Degraded", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetHealth_Returns503_WhenDatabaseIsUnreachable()
    {
        await using var brokenDbFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                services.RemoveAll<ApplicationDbContext>();

                var missingPath = Path.Combine(Path.GetTempPath(), $"snapstagram-missing-{Guid.NewGuid():N}", "missing.db");
                services.AddDbContext<ApplicationDbContext>(options =>
                    options.UseSqlite($"DataSource={missingPath};Mode=ReadOnly"));
            });
        });

        using var client = brokenDbFactory.CreateClient();
        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Unhealthy", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Unhealthy", doc.RootElement.GetProperty("checks").GetProperty("database").GetProperty("status").GetString());
    }
}

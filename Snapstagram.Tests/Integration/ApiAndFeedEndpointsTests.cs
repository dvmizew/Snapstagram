using System.Net;
using System.Text.Json;
using Snapstagram.Models;
using Snapstagram.Tests.Helpers;
using Xunit;

namespace Snapstagram.Tests.Integration;

public class ApiAndFeedEndpointsTests : IClassFixture<SnapstagramWebApplicationFactory>
{
    private readonly SnapstagramWebApplicationFactory _factory;

    public ApiAndFeedEndpointsTests(SnapstagramWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SearchUsers_ShortQuery_ReturnsEmptyArray()
    {
        using var client = _factory.CreateNoRedirectClient();

        var response = await client.GetAsync("/api/Search/users?query=a");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(0, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task SearchUsers_RespectsPrivacyAndActiveStatus()
    {
        var publicUserId = $"pub-{Guid.NewGuid():N}";
        var privateUserId = $"priv-{Guid.NewGuid():N}";
        var inactiveUserId = $"inact-{Guid.NewGuid():N}";
        var tag = $"Searchable{Guid.NewGuid():N}"[..16];

        await _factory.SeedAsync(async db =>
        {
            db.Users.AddRange(
                new ApplicationUser
                {
                    Id = publicUserId,
                    UserName = $"{publicUserId}@test.local",
                    Email = $"{publicUserId}@test.local",
                    FirstName = tag,
                    LastName = "Public",
                    IsActive = true,
                    IsProfilePublic = true
                },
                new ApplicationUser
                {
                    Id = privateUserId,
                    UserName = $"{privateUserId}@test.local",
                    Email = $"{privateUserId}@test.local",
                    FirstName = tag,
                    LastName = "Private",
                    IsActive = true,
                    IsProfilePublic = false
                },
                new ApplicationUser
                {
                    Id = inactiveUserId,
                    UserName = $"{inactiveUserId}@test.local",
                    Email = $"{inactiveUserId}@test.local",
                    FirstName = tag,
                    LastName = "Inactive",
                    IsActive = false,
                    IsProfilePublic = true
                });
            await db.SaveChangesAsync();
        });

        // Anonymous caller: sees only active public profile, and email is redacted (null)
        using var anonClient = _factory.CreateNoRedirectClient();
        var anonResponse = await anonClient.GetAsync($"/api/Search/users?query={tag}");
        Assert.Equal(HttpStatusCode.OK, anonResponse.StatusCode);

        using (var anonDoc = JsonDocument.Parse(await anonResponse.Content.ReadAsStringAsync()))
        {
            var items = anonDoc.RootElement.EnumerateArray().ToList();
            var only = Assert.Single(items);
            Assert.Equal(publicUserId, only.GetProperty("id").GetString());
            Assert.Equal(JsonValueKind.Null, only.GetProperty("email").ValueKind);
        }

        // Authenticated caller: sees active public + private profiles with email, still excludes inactive
        using var authClient = _factory.CreateAuthenticatedClient(publicUserId, $"{publicUserId}@test.local", UserRoles.RegisteredUser);
        var authResponse = await authClient.GetAsync($"/api/Search/users?query={tag}");
        Assert.Equal(HttpStatusCode.OK, authResponse.StatusCode);

        using (var authDoc = JsonDocument.Parse(await authResponse.Content.ReadAsStringAsync()))
        {
            var ids = authDoc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToHashSet();
            Assert.Contains(publicUserId, ids);
            Assert.Contains(privateUserId, ids);
            Assert.DoesNotContain(inactiveUserId, ids);

            var privateEntry = authDoc.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetString() == privateUserId);
            Assert.Equal($"{privateUserId}@test.local", privateEntry.GetProperty("email").GetString());
        }
    }

    [Fact]
    public async Task Feed_AuthenticatedUser_ShowsVisiblePostsAndExcludesDeletedAndPrivateStrangers()
    {
        var viewerId = $"viewer-{Guid.NewGuid():N}";
        var strangerId = $"stranger-{Guid.NewGuid():N}";
        var ownCaption = $"OwnPost-{Guid.NewGuid():N}";
        var deletedCaption = $"DeletedPost-{Guid.NewGuid():N}";
        var privateStrangerCaption = $"PrivateStrangerPost-{Guid.NewGuid():N}";

        await _factory.SeedAsync(async db =>
        {
            db.Users.AddRange(
                new ApplicationUser
                {
                    Id = viewerId,
                    UserName = $"{viewerId}@test.local",
                    Email = $"{viewerId}@test.local",
                    FirstName = "Viewer",
                    LastName = "User",
                    IsProfilePublic = false
                },
                new ApplicationUser
                {
                    Id = strangerId,
                    UserName = $"{strangerId}@test.local",
                    Email = $"{strangerId}@test.local",
                    FirstName = "Private",
                    LastName = "Stranger",
                    IsProfilePublic = false
                });

            db.Posts.AddRange(
                new Post { UserId = viewerId, Caption = ownCaption, IsActive = true, IsDeleted = false },
                new Post { UserId = viewerId, Caption = deletedCaption, IsActive = true, IsDeleted = true },
                new Post { UserId = strangerId, Caption = privateStrangerCaption, IsActive = true, IsDeleted = false });

            await db.SaveChangesAsync();
        });

        using var client = _factory.CreateAuthenticatedClient(viewerId, $"{viewerId}@test.local", UserRoles.RegisteredUser);
        var response = await client.GetAsync("/Feed");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(ownCaption, html);
        Assert.DoesNotContain(deletedCaption, html);
        Assert.DoesNotContain(privateStrangerCaption, html);
    }

    [Fact]
    public async Task NotificationsApi_CrudFlow_WorksEndToEnd()
    {
        var userId = $"notif-api-{Guid.NewGuid():N}";
        int seededNotificationId = 0;

        await _factory.SeedAsync(async db =>
        {
            db.Users.Add(new ApplicationUser
            {
                Id = userId,
                UserName = $"{userId}@test.local",
                Email = $"{userId}@test.local",
                FirstName = "Notif",
                LastName = "Tester"
            });
            var notif = new Notification
            {
                UserId = userId,
                Message = "Welcome to Snapstagram",
                Type = NotificationType.Information,
                IsRead = false
            };
            db.Notifications.Add(notif);
            await db.SaveChangesAsync();
            seededNotificationId = notif.Id;
        });

        using var client = _factory.CreateAuthenticatedClient(userId, $"{userId}@test.local", UserRoles.RegisteredUser);

        // 1. Check unread count == 1
        var countRes = await client.GetAsync("/Notification/GetCount");
        Assert.Equal(HttpStatusCode.OK, countRes.StatusCode);
        using (var doc = JsonDocument.Parse(await countRes.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
        }

        // 2. Fetch recent notifications
        var recentRes = await client.GetAsync("/Notification/GetRecent");
        Assert.Equal(HttpStatusCode.OK, recentRes.StatusCode);
        using (var doc = JsonDocument.Parse(await recentRes.Content.ReadAsStringAsync()))
        {
            var items = doc.RootElement.GetProperty("notifications");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal("Welcome to Snapstagram", items[0].GetProperty("message").GetString());
        }

        // 3. Mark all as read -> count becomes 0
        var readAllRes = await client.PostAsync("/Notification/MarkAllAsRead", content: null);
        Assert.Equal(HttpStatusCode.OK, readAllRes.StatusCode);

        var afterReadRes = await client.GetAsync("/Notification/GetCount");
        using (var doc = JsonDocument.Parse(await afterReadRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal(0, doc.RootElement.GetProperty("count").GetInt32());
        }

        // 4. Delete notification -> list becomes empty
        var deleteRes = await client.PostAsync(
            "/Notification/Delete",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("notificationId", seededNotificationId.ToString())]));
        Assert.Equal(HttpStatusCode.OK, deleteRes.StatusCode);

        var afterDeleteRes = await client.GetAsync("/Notification/GetRecent");
        using (var doc = JsonDocument.Parse(await afterDeleteRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal(0, doc.RootElement.GetProperty("notifications").GetArrayLength());
        }
    }

    [Fact]
    public async Task ChatApi_CreateGroupAndSendMessage_ValidatesAndPersists()
    {
        var creatorId = $"chat-creator-{Guid.NewGuid():N}";
        var memberId = $"chat-member-{Guid.NewGuid():N}";

        await _factory.SeedAsync(async db =>
        {
            db.Users.AddRange(
                new ApplicationUser { Id = creatorId, UserName = $"{creatorId}@test.local", Email = $"{creatorId}@test.local", FirstName = "Creator", LastName = "One" },
                new ApplicationUser { Id = memberId, UserName = $"{memberId}@test.local", Email = $"{memberId}@test.local", FirstName = "Member", LastName = "Two" });
            await db.SaveChangesAsync();
        });

        using var client = _factory.CreateAuthenticatedClient(creatorId, $"{creatorId}@test.local", UserRoles.RegisteredUser);

        // Missing group name fails validation
        var badGroupRes = await client.PostAsync("/Chat/CreateGroup", new FormUrlEncodedContent([
            new KeyValuePair<string, string>("Name", "   "),
            new KeyValuePair<string, string>("MemberIds", memberId)
        ]));
        Assert.Equal(HttpStatusCode.OK, badGroupRes.StatusCode);
        using (var doc = JsonDocument.Parse(await badGroupRes.Content.ReadAsStringAsync()))
        {
            Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
        }

        // Valid group creation succeeds
        var createGroupRes = await client.PostAsync("/Chat/CreateGroup", new FormUrlEncodedContent([
            new KeyValuePair<string, string>("Name", "Weekend Trip"),
            new KeyValuePair<string, string>("Description", "Planning photos"),
            new KeyValuePair<string, string>("MemberIds", memberId)
        ]));
        Assert.Equal(HttpStatusCode.OK, createGroupRes.StatusCode);

        int groupId;
        using (var doc = JsonDocument.Parse(await createGroupRes.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            groupId = doc.RootElement.GetProperty("groupId").GetInt32();
            Assert.True(groupId > 0);
        }

        // Send a message to the created group
        var sendRes = await client.PostAsync("/Chat/SendMessage", new FormUrlEncodedContent([
            new KeyValuePair<string, string>("GroupId", groupId.ToString()),
            new KeyValuePair<string, string>("Content", "Hello everyone!")
        ]));
        Assert.Equal(HttpStatusCode.OK, sendRes.StatusCode);
        using (var doc = JsonDocument.Parse(await sendRes.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("messageId").GetInt32() > 0);
        }
    }

    [Fact]
    public async Task OpenApiAndSwaggerUi_AreAvailableInDevelopment()
    {
        using var client = _factory.CreateNoRedirectClient();

        var openApiRes = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiRes.StatusCode);

        using var doc = JsonDocument.Parse(await openApiRes.Content.ReadAsStringAsync());
        var paths = doc.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/Search/users", out _));
        Assert.True(paths.TryGetProperty("/api/albumphotos/{photoId}/like", out _));

        var swaggerUiRes = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swaggerUiRes.StatusCode);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Snapstagram.Hubs;
using Snapstagram.Models;
using Snapstagram.Services;
using Snapstagram.Tests.Helpers;
using Xunit;

namespace Snapstagram.Tests.Unit;

public class NotificationServiceTests
{
    private static async Task<ApplicationUser> CreateUserAsync(SqliteDbContextScope db, string id, string email)
    {
        var user = new ApplicationUser
        {
            Id = id,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FirstName = "Test",
            LastName = id
        };
        db.Context.Users.Add(user);
        await db.Context.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task SendNotificationAsync_PersistsNotificationAndBroadcastsViaSignalR()
    {
        await using var db = new SqliteDbContextScope();
        var user = await CreateUserAsync(db, "user-notif-1", "notif1@test.local");
        var hub = new FakeHubContext<NotificationHub>();
        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, hub);

        await service.SendNotificationAsync(user.Id, "Alice liked your post", NotificationType.Like, "42", "Alice");

        var saved = await db.Context.Notifications.SingleAsync(n => n.UserId == user.Id);
        Assert.Equal("Alice liked your post", saved.Message);
        Assert.Equal(NotificationType.Like, saved.Type);
        Assert.Equal("42", saved.RelatedItemId);
        Assert.Equal("Alice", saved.SenderName);
        Assert.False(saved.IsRead);

        Assert.Equal(2, hub.Invocations.Count);
        Assert.Equal($"user_{user.Id}", hub.Invocations[0].GroupName);
        Assert.Equal("ReceiveNotification", hub.Invocations[0].Method);
        Assert.Equal("UpdateNotificationCount", hub.Invocations[1].Method);
        Assert.Equal(1, hub.Invocations[1].Args[0]);
    }

    [Fact]
    public async Task SendNotificationAsync_StillPersists_WhenSignalRBroadcastThrows()
    {
        await using var db = new SqliteDbContextScope();
        var user = await CreateUserAsync(db, "user-notif-err", "notiferr@test.local");
        var failingHub = new FakeHubContext<NotificationHub>(new InvalidOperationException("Hub unavailable"));
        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, failingHub);

        await service.SendNotificationAsync(user.Id, "Still saved", NotificationType.System);

        var count = await db.Context.Notifications.CountAsync(n => n.UserId == user.Id);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task GetUserNotificationsAsync_ReturnsOnlyTargetUserOrderedNewestFirst()
    {
        await using var db = new SqliteDbContextScope();
        var alice = await CreateUserAsync(db, "alice", "alice@test.local");
        var bob = await CreateUserAsync(db, "bob", "bob@test.local");

        var now = DateTime.UtcNow;
        db.Context.Notifications.AddRange(
            new Notification { UserId = alice.Id, Message = "Older", Type = NotificationType.Information, CreatedAt = now.AddMinutes(-10) },
            new Notification { UserId = alice.Id, Message = "Newer", Type = NotificationType.Comment, CreatedAt = now },
            new Notification { UserId = bob.Id, Message = "Other user", Type = NotificationType.Like, CreatedAt = now.AddMinutes(5) });
        await db.Context.SaveChangesAsync();

        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, new FakeHubContext<NotificationHub>());
        var results = await service.GetUserNotificationsAsync(alice.Id);

        Assert.Equal(2, results.Count);
        Assert.Equal("Newer", results[0].Message);
        Assert.Equal("Older", results[1].Message);
    }

    [Fact]
    public async Task MarkNotificationAsReadAsync_MarksOnceAndUpdatesUnreadCount()
    {
        await using var db = new SqliteDbContextScope();
        var user = await CreateUserAsync(db, "user-read", "read@test.local");
        var hub = new FakeHubContext<NotificationHub>();
        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, hub);

        var notif = new Notification { UserId = user.Id, Message = "Unread", Type = NotificationType.Like, IsRead = false };
        db.Context.Notifications.Add(notif);
        await db.Context.SaveChangesAsync();

        await service.MarkNotificationAsReadAsync(notif.Id);
        Assert.Equal(0, await service.GetUnreadNotificationCountAsync(user.Id));
        Assert.Equal(2, hub.Invocations.Count);

        // Calling again on an already-read notification should be a no-op
        await service.MarkNotificationAsReadAsync(notif.Id);
        Assert.Equal(2, hub.Invocations.Count);
    }

    [Fact]
    public async Task MarkAllNotificationsAsReadAsync_OnlyAffectsTargetUser()
    {
        await using var db = new SqliteDbContextScope();
        var alice = await CreateUserAsync(db, "alice-all", "aliceall@test.local");
        var bob = await CreateUserAsync(db, "bob-all", "boball@test.local");

        db.Context.Notifications.AddRange(
            new Notification { UserId = alice.Id, Message = "A1", Type = NotificationType.Like, IsRead = false },
            new Notification { UserId = alice.Id, Message = "A2", Type = NotificationType.Comment, IsRead = false },
            new Notification { UserId = bob.Id, Message = "B1", Type = NotificationType.Like, IsRead = false });
        await db.Context.SaveChangesAsync();

        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, new FakeHubContext<NotificationHub>());
        await service.MarkAllNotificationsAsReadAsync(alice.Id);

        Assert.Equal(0, await service.GetUnreadNotificationCountAsync(alice.Id));
        Assert.Equal(1, await service.GetUnreadNotificationCountAsync(bob.Id));
    }

    [Fact]
    public async Task DeleteNotificationAsync_DoesNotDeleteAnotherUsersNotification()
    {
        await using var db = new SqliteDbContextScope();
        var owner = await CreateUserAsync(db, "owner", "owner@test.local");
        var intruder = await CreateUserAsync(db, "intruder", "intruder@test.local");

        var notif = new Notification { UserId = owner.Id, Message = "Private alert", Type = NotificationType.Warning };
        db.Context.Notifications.Add(notif);
        await db.Context.SaveChangesAsync();

        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, new FakeHubContext<NotificationHub>());

        await service.DeleteNotificationAsync(notif.Id, intruder.Id);
        Assert.NotNull(await db.Context.Notifications.FindAsync(notif.Id));

        await service.DeleteNotificationAsync(notif.Id, owner.Id);
        Assert.Null(await db.Context.Notifications.FindAsync(notif.Id));
    }

    [Fact]
    public async Task DeleteAllNotificationsAsync_RemovesOnlyTargetUsersNotifications()
    {
        await using var db = new SqliteDbContextScope();
        var alice = await CreateUserAsync(db, "alice-del", "alicedel@test.local");
        var bob = await CreateUserAsync(db, "bob-del", "bobdel@test.local");

        db.Context.Notifications.AddRange(
            new Notification { UserId = alice.Id, Message = "A1", Type = NotificationType.System },
            new Notification { UserId = alice.Id, Message = "A2", Type = NotificationType.System },
            new Notification { UserId = bob.Id, Message = "B1", Type = NotificationType.System });
        await db.Context.SaveChangesAsync();

        var service = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, new FakeHubContext<NotificationHub>());
        await service.DeleteAllNotificationsAsync(alice.Id);

        Assert.Empty(await service.GetUserNotificationsAsync(alice.Id));
        Assert.Single(await service.GetUserNotificationsAsync(bob.Id));
    }
}

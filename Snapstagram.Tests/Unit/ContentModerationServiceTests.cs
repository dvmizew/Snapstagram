using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Snapstagram.Hubs;
using Snapstagram.Models;
using Snapstagram.Services;
using Snapstagram.Tests.Helpers;
using Xunit;

namespace Snapstagram.Tests.Unit;

public class ContentModerationServiceTests
{
    private static (ContentModerationService Moderation, NotificationService Notifications, FakeHubContext<NotificationHub> Hub)
        CreateServices(SqliteDbContextScope db)
    {
        var hub = new FakeHubContext<NotificationHub>();
        var notificationService = new NotificationService(db.Context, NullLogger<NotificationService>.Instance, hub);
        var moderationService = new ContentModerationService(db.Context, notificationService, NullLogger<ContentModerationService>.Instance);
        return (moderationService, notificationService, hub);
    }

    private static async Task<ApplicationUser> CreateUserAsync(SqliteDbContextScope db, string id, string email)
    {
        var user = new ApplicationUser
        {
            Id = id,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FirstName = "User",
            LastName = id
        };
        db.Context.Users.Add(user);
        await db.Context.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task RemovePostAsync_SoftDeletesPostAndNotifiesAuthor()
    {
        await using var db = new SqliteDbContextScope();
        var author = await CreateUserAsync(db, "post-author", "author@test.local");
        var post = new Post { UserId = author.Id, Caption = "Violation post", IsDeleted = false };
        db.Context.Posts.Add(post);
        await db.Context.SaveChangesAsync();

        var (moderation, _, hub) = CreateServices(db);

        await moderation.RemovePostAsync(post.Id, "admin-id", "Spam content");

        var updated = await db.Context.Posts.SingleAsync(p => p.Id == post.Id);
        Assert.True(updated.IsDeleted);
        Assert.Equal("Spam content", updated.DeleteReason);
        Assert.Equal("admin-id", updated.DeletedByUserId);
        Assert.NotNull(updated.DeletedAt);

        var notification = await db.Context.Notifications.SingleAsync(n => n.UserId == author.Id);
        Assert.Equal(NotificationType.ContentRemoved, notification.Type);
        Assert.Contains("Spam content", notification.Message);
        Assert.Equal(post.Id.ToString(), notification.RelatedItemId);
        Assert.Contains(hub.Invocations, i => i.Method == "ReceiveNotification" && i.GroupName == $"user_{author.Id}");
    }

    [Fact]
    public async Task RemoveCommentAsync_SoftDeletesCommentAndNotifiesAuthor()
    {
        await using var db = new SqliteDbContextScope();
        var author = await CreateUserAsync(db, "comment-author", "commenter@test.local");
        var post = new Post { UserId = author.Id, Caption = "Parent post" };
        db.Context.Posts.Add(post);
        await db.Context.SaveChangesAsync();

        var comment = new Comment { PostId = post.Id, UserId = author.Id, Content = "Rude comment" };
        db.Context.Comments.Add(comment);
        await db.Context.SaveChangesAsync();

        var (moderation, _, _) = CreateServices(db);

        await moderation.RemoveCommentAsync(comment.Id, "admin-id", "Harassment");

        var updated = await db.Context.Comments.SingleAsync(c => c.Id == comment.Id);
        Assert.True(updated.IsDeleted);
        Assert.Equal("Harassment", updated.DeleteReason);
        Assert.Equal("admin-id", updated.DeletedByUserId);
        Assert.NotNull(updated.DeletedAt);

        var notification = await db.Context.Notifications.SingleAsync(n => n.UserId == author.Id);
        Assert.Equal(NotificationType.ContentRemoved, notification.Type);
        Assert.Contains("Harassment", notification.Message);
    }

    [Fact]
    public async Task RemoveMessageAsync_SoftDeletesMessageAndNotifiesSender()
    {
        await using var db = new SqliteDbContextScope();
        var sender = await CreateUserAsync(db, "msg-sender", "sender@test.local");
        var recipient = await CreateUserAsync(db, "msg-recipient", "recipient@test.local");
        var message = new Message { SenderId = sender.Id, RecipientId = recipient.Id, Content = "Phishing link" };
        db.Context.Messages.Add(message);
        await db.Context.SaveChangesAsync();

        var (moderation, _, _) = CreateServices(db);

        await moderation.RemoveMessageAsync(message.Id, "admin-id", "Phishing");

        var updated = await db.Context.Messages.SingleAsync(m => m.Id == message.Id);
        Assert.True(updated.IsDeleted);
        Assert.Equal("Phishing", updated.DeleteReason);
        Assert.Equal("admin-id", updated.DeletedByUserId);
        Assert.NotNull(updated.DeletedAt);

        var notification = await db.Context.Notifications.SingleAsync(n => n.UserId == sender.Id);
        Assert.Equal(NotificationType.ContentRemoved, notification.Type);
        Assert.Contains("Phishing", notification.Message);
    }

    [Fact]
    public async Task GetReportedContent_ExcludesSoftDeletedItemsAndOrdersNewestFirst()
    {
        await using var db = new SqliteDbContextScope();
        var user = await CreateUserAsync(db, "mod-list-user", "modlist@test.local");
        var now = DateTime.UtcNow;

        var activeOld = new Post { UserId = user.Id, Caption = "Old", CreatedAt = now.AddHours(-2), IsDeleted = false };
        var activeNew = new Post { UserId = user.Id, Caption = "New", CreatedAt = now, IsDeleted = false };
        var deleted = new Post { UserId = user.Id, Caption = "Deleted", CreatedAt = now.AddMinutes(5), IsDeleted = true };
        db.Context.Posts.AddRange(activeOld, activeNew, deleted);
        await db.Context.SaveChangesAsync();

        var (moderation, _, _) = CreateServices(db);
        var posts = await moderation.GetReportedPostsAsync();

        Assert.Equal(2, posts.Count);
        Assert.Equal("New", posts[0].Caption);
        Assert.Equal("Old", posts[1].Caption);
    }

    [Fact]
    public async Task RemoveMethods_ThrowArgumentException_WhenItemDoesNotExist()
    {
        await using var db = new SqliteDbContextScope();
        var (moderation, _, _) = CreateServices(db);

        await Assert.ThrowsAsync<ArgumentException>(() => moderation.RemovePostAsync(9999, "admin-id", "Missing"));
        await Assert.ThrowsAsync<ArgumentException>(() => moderation.RemoveCommentAsync(9999, "admin-id", "Missing"));
        await Assert.ThrowsAsync<ArgumentException>(() => moderation.RemoveMessageAsync(9999, "admin-id", "Missing"));
    }
}

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snapstagram.Data;
using Snapstagram.Models;
using Snapstagram.Pages;
using Snapstagram.Pages.Account;
using Xunit;

namespace Snapstagram.Tests.Unit;

public class ModelValidationTests
{
    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(model);
        Validator.TryValidateObject(model, context, results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void RegisterInputModel_ValidInput_PassesValidation()
    {
        var input = new RegisterModel.InputModel
        {
            FirstName = "Jane",
            LastName = "Doe",
            Email = "jane.doe@example.com",
            Password = "Password1",
            ConfirmPassword = "Password1"
        };

        var errors = Validate(input);

        Assert.Empty(errors);
    }

    [Fact]
    public void RegisterInputModel_InvalidFields_ReportsExpectedMemberErrors()
    {
        var input = new RegisterModel.InputModel
        {
            FirstName = "J",
            LastName = "D",
            Email = "not-an-email",
            Password = "123",
            ConfirmPassword = "456"
        };

        var errors = Validate(input);
        var memberNames = errors.SelectMany(e => e.MemberNames).ToHashSet();

        Assert.Contains(nameof(RegisterModel.InputModel.FirstName), memberNames);
        Assert.Contains(nameof(RegisterModel.InputModel.LastName), memberNames);
        Assert.Contains(nameof(RegisterModel.InputModel.Email), memberNames);
        Assert.Contains(nameof(RegisterModel.InputModel.Password), memberNames);
        Assert.Contains(nameof(RegisterModel.InputModel.ConfirmPassword), memberNames);
    }

    [Fact]
    public void FeedCommentInputModel_ValidatesRequiredAndMaxLength()
    {
        var empty = new FeedModel.CommentInputModel { PostId = 1, Content = "" };
        Assert.Contains(Validate(empty), e => e.MemberNames.Contains(nameof(FeedModel.CommentInputModel.Content)));

        var tooLong = new FeedModel.CommentInputModel { PostId = 1, Content = new string('a', 501) };
        Assert.Contains(Validate(tooLong), e => e.MemberNames.Contains(nameof(FeedModel.CommentInputModel.Content)));

        var valid = new FeedModel.CommentInputModel { PostId = 1, Content = "Great photo!" };
        Assert.Empty(Validate(valid));
    }

    [Fact]
    public void ApplicationDbContext_HasNoPendingModelChanges_AgainstMigrationsSnapshot()
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SnapstagramModelCheck"));
        services.AddDefaultIdentity<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Assert.False(context.Database.HasPendingModelChanges());
    }
}

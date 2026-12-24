using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class CommentTests
{
    private const int Asker = 10;
    private const int Asked = 11;
    private const int SomeoneElse = 12;

    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);

    private static readonly WorkItem Item = WorkItem.Create(
        new Project { OrganizationId = 3, Name = "Website" }, WorkItemType.Issue, 1, 1, null,
        new WorkItemContent("Export fails", "", "", []), Asker, Now, out _)!;

    [Fact]
    public void Create_MakesAComment_UnderTheItemsOrganization()
    {
        var comment = Comment.Create(Item, "Looks **good**", null, Asker, Now);

        Assert.Equal((3, Item.Id, Asker, Now), (comment.OrganizationId, comment.WorkItemId, comment.UserId, comment.AtUtc));
        Assert.Equal("Looks **good**", comment.Text);
        Assert.Null(comment.AddressedToUserId);
        Assert.Null(comment.ReasonToKeep);
    }

    [Fact]
    public void Reply_ByThePersonWhoIsAsked_AnswersTheQuestion_TheFirstTimeOnly()
    {
        var question = Ask();

        var before = question.Reply("I would ask Bob", SomeoneElse, Now.AddHours(1), out _)!;
        Assert.Null(question.AnsweredAtUtc);

        var answer = question.Reply("The second one", Asked, Now.AddHours(2), out var error)!;
        var after = question.Reply("Or the third", Asked, Now.AddHours(3), out _)!;

        Assert.Null(error);
        Assert.Equal(Now.AddHours(2), question.AnsweredAtUtc);
        Assert.Equal([before, answer, after], question.Replies);
        Assert.Equal([false, true, false], question.Replies.Select(question.IsAnsweredBy));
        Assert.Equal((3, question.Id, null), (answer.OrganizationId, answer.ReplyToCommentId, answer.AddressedToUserId));
    }

    [Fact]
    public void Reply_ToACommentThatIsNoQuestion_IsRefused()
    {
        var comment = Comment.Create(Item, "Looks good", null, Asker, Now);

        Assert.Null(comment.Reply("Thanks", Asked, Now, out var error));

        Assert.Equal("Only a question can be replied to.", error);
        Assert.Empty(comment.Replies);
    }

    [Fact]
    public void Edit_ReplacesTheText_AndSaysWhen()
    {
        var question = Ask();

        Assert.Null(question.Edit("Which button?", Now.AddHours(1)));

        Assert.Equal(("Which button?", Now.AddHours(1)), (question.Text, question.EditedAtUtc));
    }

    [Fact]
    public void AQuestionWithAReply_AndTheReply_StayAsTheyAre()
    {
        var question = Ask();
        var reply = question.Reply("I would ask Bob", SomeoneElse, Now, out _)!;

        Assert.NotNull(question.ReasonToKeep);
        Assert.NotNull(reply.ReasonToKeep);
        Assert.Equal(question.ReasonToKeep, question.Edit("Something else", Now));
        Assert.Equal(("Which one?", null), (question.Text, question.EditedAtUtc));
    }

    private static Comment Ask() => Comment.Create(Item, "Which one?", Asked, Asker, Now);
}

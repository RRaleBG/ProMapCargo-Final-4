using ProMapCargo.Api.Services.Communication;

namespace ProMapCargo.Tests;

public class MessageContactsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Everyone_is_listed_also_without_a_conversation()
    {
        var a = new MessagePerson(Guid.NewGuid(), "Ana", ["Driver"]);
        var b = new MessagePerson(Guid.NewGuid(), "Boris", ["Dispatcher"]);

        var list = MessageContacts.Build([b, a], []);

        Assert.Equal(["Ana", "Boris"], list.Select(x => x.Name));
        Assert.All(list, x => Assert.Null(x.LastText));
    }

    [Fact]
    public void Unread_first_then_most_recent_then_by_name()
    {
        var old = new MessagePerson(Guid.NewGuid(), "Stari", ["Driver"]);
        var recent = new MessagePerson(Guid.NewGuid(), "Skori", ["Driver"]);
        var unread = new MessagePerson(Guid.NewGuid(), "Neprocitan", ["Driver"]);
        var none = new MessagePerson(Guid.NewGuid(), "Aca", ["Driver"]);

        var list = MessageContacts.Build(
            [none, old, recent, unread],
            [
                new ConversationSummary(old.UserId, "staro", Now.AddDays(-2), true, 0),
                new ConversationSummary(recent.UserId, "skoro", Now.AddHours(-1), false, 0),
                new ConversationSummary(unread.UserId, "novo", Now.AddDays(-3), false, 2),
            ]);

        Assert.Equal(["Neprocitan", "Skori", "Stari", "Aca"], list.Select(x => x.Name));
        Assert.Equal(2, list[0].Unread);
        Assert.True(list[2].LastFromMe);
    }

    [Fact]
    public void The_photo_goes_with_the_person()
    {
        var a = new MessagePerson(Guid.NewGuid(), "Ana", ["Driver"], "/api/files/1/inline");

        var list = MessageContacts.Build([a], [new ConversationSummary(a.UserId, "x", Now, false, 1)]);

        Assert.Equal("/api/files/1/inline", list[0].PhotoUrl);
    }

    [Theory]
    [InlineData(new[] { "Driver", "Administrator" }, "Administrator")]
    [InlineData(new[] { "Master", "Administrator" }, "Master")]
    [InlineData(new[] { "Dispatcher" }, "Dispečer")]
    [InlineData(new[] { "Driver" }, "Vozač")]
    [InlineData(new string[0], "")]
    public void The_highest_role_is_shown(string[] roles, string expected)
        => Assert.Equal(expected, MessageContacts.RoleLabel(roles));
}

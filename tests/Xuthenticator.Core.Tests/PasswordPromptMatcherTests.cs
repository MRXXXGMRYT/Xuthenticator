using Xuthenticator.Core.Services;

namespace Xuthenticator.Core.Tests;

public class PasswordPromptMatcherTests
{
    private static readonly PasswordPromptContext EmptyContext = new(string.Empty, string.Empty, string.Empty, string.Empty);

    private static PasswordPromptCandidate Entry(string name, string account, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), name, account);

    [Fact]
    public void Rank_TitleMatchComesFirst()
    {
        var discord = Entry("Discord", "gamer@example.com");
        var steam = Entry("Steam", "player@example.com");

        var ranked = PasswordPromptMatcher.Rank(
            [discord, steam],
            new PasswordPromptContext("Steam Sign In - Microsoft Edge", "msedge", "Password", "password"));

        Assert.Equal(steam.Id, ranked[0].Id);
        Assert.Equal(discord.Id, ranked[1].Id);
    }

    [Fact]
    public void Rank_ProcessMatchComesFirst()
    {
        var chrome = Entry("Chrome", "me@example.com");
        var discord = Entry("Discord", "gamer@example.com");
        var github = Entry("GitHub", "octocat@example.com");

        var ranked = PasswordPromptMatcher.Rank(
            [chrome, discord, github],
            new PasswordPromptContext("Account", "discord.exe", "Password", "password"));

        Assert.Equal(discord.Id, ranked[0].Id);
    }

    [Fact]
    public void Rank_AccountDomainAndLocalPartInfluenceOrdering()
    {
        var other = Entry("Portal", "someone@other.org");
        var matchingDomain = Entry("Portal", "alice@example.com");
        var matchingLocal = Entry("Portal", "alice@other.org");

        var ranked = PasswordPromptMatcher.Rank(
            [other, matchingDomain, matchingLocal],
            new PasswordPromptContext("example.com portal - alice", "chrome", "Password", ""));

        Assert.Contains(matchingDomain, ranked.Take(2));
        Assert.Equal(other.Id, ranked[^1].Id);
    }

    [Fact]
    public void Rank_FieldNameCanBoostEntryName()
    {
        var generic = Entry("Alpha", "alpha@example.com");
        var steam = Entry("Steam", "player@example.com");

        var ranked = PasswordPromptMatcher.Rank(
            [generic, steam],
            new PasswordPromptContext("Sign in", "someapp", "Steam password", "steam-password"));

        Assert.Equal(steam.Id, ranked[0].Id);
    }

    [Fact]
    public void Rank_NoMatches_ReturnsAlphabeticalOrderAndCapsResults()
    {
        var zed = Entry("Zed", "zed@example.com");
        var alpha = Entry("Alpha", "alpha@example.com");
        var middle = Entry("Middle", "middle@example.com");
        var nameless = Entry("", "aaa@example.com");

        var ranked = PasswordPromptMatcher.Rank([zed, alpha, middle, nameless], EmptyContext, maxResults: 3);

        Assert.Equal(3, ranked.Count);
        Assert.Equal(nameless.Id, ranked[0].Id); // empty name falls back to account "aaa@..."
        Assert.Equal(alpha.Id, ranked[1].Id);
        Assert.Equal(middle.Id, ranked[2].Id);
    }

    [Fact]
    public void Rank_RespectsMaxResultsAfterOrdering()
    {
        var entries = Enumerable.Range(1, 12)
            .Select(i => Entry($"Service{i:00}", $"user{i}@example.com"))
            .ToList();
        var target = entries[11];

        var ranked = PasswordPromptMatcher.Rank(
            entries,
            new PasswordPromptContext("Service12 login", "browser", "Password", "password"),
            maxResults: 2);

        Assert.Equal(2, ranked.Count);
        Assert.Equal(target.Id, ranked[0].Id);
    }

    [Fact]
    public void Rank_IgnoresCaseAndWhitespace()
    {
        var entry = Entry("  GitHub  ", "  OctoCat@GitHub.com ");

        var ranked = PasswordPromptMatcher.Rank(
            [entry],
            new PasswordPromptContext("GITHUB.COM · Sign in", "Chrome", "Password", "password"));

        Assert.Single(ranked);
        Assert.Equal(entry.Id, ranked[0].Id);
    }

    [Fact]
    public void Rank_EmptyInputsReturnEmpty()
    {
        var entry = Entry("Steam", "player@example.com");

        Assert.Empty(PasswordPromptMatcher.Rank([], EmptyContext));
        Assert.Empty(PasswordPromptMatcher.Rank([entry], EmptyContext, maxResults: 0));
        Assert.Single(PasswordPromptMatcher.Rank([entry], new PasswordPromptContext("", "", "", "")));
    }
}

using PicPaste.Core.Search;

namespace PicPaste.Tests;

public class FuzzySearchTests
{
    [Theory]
    [InlineData("thumbs", "reactions thumbs up", true)]
    [InlineData("THUMBS", "reactions thumbs up", true)]      // case-insensitive
    [InlineData("thmbup", "reactions thumbs up", true)]      // subsequence
    [InlineData("react up", "reactions thumbs up", true)]    // every word must match, any order
    [InlineData("up react", "reactions thumbs up", true)]
    [InlineData("xyz", "reactions thumbs up", false)]
    [InlineData("react zzz", "reactions thumbs up", false)]  // one word fails -> no match
    [InlineData("", "anything", true)]                       // empty query matches all
    public void Matches(string query, string text, bool expected) =>
        Assert.Equal(expected, FuzzySearch.Score(query, text) > 0);

    [Fact]
    public void ExactSubstringBeatsScatteredLetters()
    {
        var exact = FuzzySearch.Score("cat", "memes cat");
        var scattered = FuzzySearch.Score("cat", "c-a-t-something");
        Assert.True(exact > scattered);
    }

    [Fact]
    public void WordStartBeatsMiddleOfWord()
    {
        Assert.True(FuzzySearch.Score("dog", "funny dog") > FuzzySearch.Score("dog", "hotdogs"));
    }

    [Fact]
    public void FolderNamesActAsTags()
    {
        var lib = TestData.Library("reactions/yes.png", "work/logo.png", "reactions/no.gif");
        var result = FuzzySearch.Filter(lib.Items, "reactions", i => i.SearchText);
        Assert.Equal(2, result.Count);
        Assert.All(result, r => Assert.Equal("reactions", r.TopFolder));
    }

    [Fact]
    public void FilterOrdersBestFirstAndKeepsOrderForTies()
    {
        var items = new[] { "big party", "party", "a pxaxrxtxy" };
        var result = FuzzySearch.Filter(items, "party", s => s);
        Assert.Equal("party", result[0]);             // starts with the word
        Assert.Equal("a pxaxrxtxy", result[^1]);      // scattered last
    }

    [Fact]
    public void EmptyQueryReturnsEverythingInOriginalOrder()
    {
        var items = new[] { "b", "a", "c" };
        Assert.Equal(items, FuzzySearch.Filter(items, "  ", s => s));
    }
}

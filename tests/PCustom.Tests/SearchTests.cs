using PCustom.Core.Search;
using Xunit;

namespace PCustom.Tests;

public class SearchTests
{
    [Fact]
    public void Start_of_name_beats_start_of_word_beats_inside()
    {
        var name = SearchRanking.Score("Spotify", "spo");
        var word = SearchRanking.Score("Música Spotify", "spo");
        var inside = SearchRanking.Score("Despotificar", "spo");
        Assert.True(name > word && word > inside && inside > 0);
    }

    [Theory]
    [InlineData("Música", "musica")]
    [InlineData("Configuración de Bluetooth", "blue")]
    [InlineData("Visual Studio Code", "vsc")]
    [InlineData("Visual Studio Code", "stu cod")]
    public void Matches_ignore_accents_and_use_initials(string name, string query) =>
        Assert.True(SearchRanking.Score(name, query) > 0);

    [Theory]
    [InlineData("Chrome", "x")]
    [InlineData("Chrome", "")]
    [InlineData("Chrome", "firefox")]
    public void No_match(string name, string query) => Assert.Equal(0, SearchRanking.Score(name, query));

    [Theory]
    [InlineData("2+2", 4)]
    [InlineData("2 + 3 * 4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("10/4", 2.5)]
    [InlineData("1,5*2", 3)]
    [InlineData("2^10", 1024)]
    [InlineData("-3+5", 2)]
    [InlineData("=7%4", 3)]
    public void Calculator_evaluates(string text, double expected) => Assert.Equal(expected, Calculator.TryEvaluate(text));

    [Theory]
    [InlineData("chrome")]
    [InlineData("2025")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("1/0")]
    [InlineData("rm -rf")]
    public void Calculator_ignores_what_is_not_arithmetic(string text) => Assert.Null(Calculator.TryEvaluate(text));

    [Fact]
    public void Results_read_in_spanish() => Assert.Equal("1.234,5", Calculator.Format(1234.5));
}

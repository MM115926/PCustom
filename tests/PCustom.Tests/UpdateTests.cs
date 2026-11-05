using PCustom.Core.Updates;
using Xunit;

namespace PCustom.Tests;

public class UpdateTests
{
    [Theory]
    [InlineData("v1.0.2", "1.0.1.0", true)]
    [InlineData("v1.0.1", "1.0.1.0", false)]
    [InlineData("1.1", "1.0.9.0", true)]
    [InlineData("v2", "1.9.9.9", true)]
    [InlineData("v1.0.0", "1.0.1.0", false)]
    [InlineData("v1.0.2-beta", "1.0.1.0", true)]
    [InlineData("latest", "1.0.1.0", false)]
    [InlineData(null, "1.0.1.0", false)]
    public void Compares_release_tags(string? tag, string installed, bool newer) =>
        Assert.Equal(newer, ReleaseVersion.IsNewer(tag, Version.Parse(installed)));
}

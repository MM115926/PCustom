using PCustom.Core.Dock;

namespace PCustom.Tests;

public class EndTaskPolicyTests
{
    [Theory]
    [InlineData("notepad", true)]
    [InlineData("chrome", true)]
    [InlineData("explorer", false)]
    [InlineData("EXPLORER", false)]
    [InlineData("ApplicationFrameHost", false)]
    [InlineData("PCustom.App", false)]
    [InlineData("svchost", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_ordinary_programs_can_be_ended(string? name, bool can) => Assert.Equal(can, EndTaskPolicy.CanEnd(name));
}

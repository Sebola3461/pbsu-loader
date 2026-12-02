using System.Linq;
using PBSLoaderCommonExtra.Core.Text;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Diagnostics;

public class NaturalComparerTests
{
    [Fact]
    public void NumbersAreComparedByValue()
    {
        string[] sorted = new[] { "Banco.10", "Banco.2", "Banco.002b", "Banco.1", "Banco", "A" }
            .OrderBy(x => x, NaturalComparer.Instance).ToArray();

        Assert.Equal(new[] { "A", "Banco", "Banco.1", "Banco.2", "Banco.002b", "Banco.10" }, sorted);
    }

    [Theory]
    [InlineData("a1", "a01", 0)]
    [InlineData("a", "b", -1)]
    [InlineData("x2", "x10", -1)]
    [InlineData("x12", "x10", 1)]
    [InlineData(null, "a", -1)]
    public void CompareFollowsTheRule(string? x, string? y, int sign)
    {
        Assert.Equal(sign, System.Math.Sign(NaturalComparer.Instance.Compare(x, y)));
    }
}

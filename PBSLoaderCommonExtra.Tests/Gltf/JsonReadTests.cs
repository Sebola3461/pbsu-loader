using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Gltf;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Gltf;

public class JsonReadTests
{
    [Fact]
    public void WrongTypesBecomeNull()
    {
        Assert.Null(JsonRead.Int(JsonNode.Parse("\"1\"")));
        Assert.Null(JsonRead.Int(JsonNode.Parse("1.5")));
        Assert.Null(JsonRead.Float(JsonNode.Parse("\"1\"")));
        Assert.Null(JsonRead.Float(new JsonArray()));
        Assert.Null(JsonRead.String(JsonNode.Parse("3")));
        Assert.Null(JsonRead.Vector3(JsonNode.Parse("[1,2]")));
        Assert.Null(JsonRead.Floats(JsonNode.Parse("[1,null,3]"), 3));
        Assert.Null(JsonRead.Ints(JsonNode.Parse("[1,null]")));
        Assert.Null(JsonRead.Ints(JsonNode.Parse("{}")));
    }

    [Fact]
    public void ValuesAreRead()
    {
        Assert.Equal(1.5f, JsonRead.Float(JsonValue.Create(1.5d)));
        Assert.Equal(2f, JsonRead.Float(JsonNode.Parse("2")));
        Assert.Equal("a", JsonRead.String(JsonNode.Parse("\"a\"")));
        Assert.Equal(new[] { 1, 2 }, JsonRead.Ints(JsonNode.Parse("[1,2]")));
        Assert.Empty(JsonRead.Ints(null)!);
        Assert.Equal(new System.Numerics.Vector3(1, 2, 3), JsonRead.Vector3(JsonNode.Parse("[1,2,3]")));
    }
}

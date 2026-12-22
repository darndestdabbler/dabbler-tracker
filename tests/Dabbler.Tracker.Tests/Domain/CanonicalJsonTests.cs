using System.Text;
using Dabbler.Tracker.Domain.Signing;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class CanonicalJsonTests
{
    [Theory]
    // Keys are sorted by ordinal value at every level, inside arrays too.
    [InlineData("""{"b":1,"a":{"d":2,"c":3},"B":[{"z":4,"y":5}]}""", """{"B":[{"y":5,"z":4}],"a":{"c":3,"d":2},"b":1}""")]
    // Arrays keep their order, and whitespace between tokens goes.
    [InlineData("""[ 3, 1, "a b", true, false, null ]""", """[3,1,"a b",true,false,null]""")]
    // Numbers keep the text they were written with.
    [InlineData("[1.0,1,1e3,-0.50]", "[1.0,1,1e3,-0.50]")]
    // HTML characters and accented letters stay as they are.
    [InlineData("""["<a href='x'>&+</a>","\u00e9"]""", """["<a href='x'>&+</a>","é"]""")]
    // The escapes JSON requires stay.
    [InlineData("""["\"","\\","\n","\u0001"]""", """["\"","\\","\n","\u0001"]""")]
    // Characters outside the BMP are written as an escaped surrogate pair.
    [InlineData("""["😀"]""", """["\uD83D\uDE00"]""")]
    public void Canonicalize_WritesTheCanonicalForm(string json, string expected)
    {
        Assert.Equal(expected, Encoding.UTF8.GetString(CanonicalJson.Canonicalize(json)));
    }

    [Fact]
    public void Canonicalize_SameContentLaidOutDifferently_GivesTheSameBytes()
    {
        var compact = CanonicalJson.Canonicalize("""{"name":"Ada","tags":["x","y"]}""");
        var indented = CanonicalJson.Canonicalize("""
            {
              "tags": [ "x", "y" ],
              "name": "Ada"
            }
            """);

        Assert.Equal(compact, indented);
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""", "$", "a")]
    [InlineData("""{"list":[{"ok":1},{"b":1,"b":1}]}""", "$.list[1]", "b")]
    public void Canonicalize_DuplicateKey_IsRefusedWithItsPath(string json, string path, string name)
    {
        var ex = Assert.Throws<CanonicalJson.DuplicateKeyException>(() => CanonicalJson.Canonicalize(json));

        Assert.Equal(path, ex.Path);
        Assert.Equal(name, ex.DuplicateName);
    }
}

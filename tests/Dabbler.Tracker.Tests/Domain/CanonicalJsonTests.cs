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
    // Only the escapes JSON.stringify writes: the short ones where they exist,
    // lowercase hex for the other control characters.
    [InlineData("""["\"","\\","\/","\u0008\u0009\u000A\u000C\u000D"]""", """["\"","\\","/","\b\t\n\f\r"]""")]
    [InlineData("""["\u0001","\u001F"]""", """["\u0001","\u001f"]""")]
    // Every other character is written as itself: U+007F, U+2028 and emoji.
    [InlineData("""["\u007f","\u2028"]""", "[\"\u007f\",\"\u2028\"]")]
    [InlineData("""["😀","\uD83D\uDE00"]""", """["😀","😀"]""")]
    // Property names follow the same rules.
    [InlineData("""{"\uD83D\uDE00\u001F":1}""", """{"😀\u001f":1}""")]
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

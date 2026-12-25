using CsvParser.Model;
using CsvParser.Parser;

namespace CsvParser.Tests;

public class PersonCsvParserTests
{
    private readonly PersonCsvParser _parser = new();

    [Fact]
    public void Parse_ValidRows_ReturnsPeopleInRowOrder()
    {
        const string csv = """
            id,first name,last name,dob
            1,Ada,Lovelace,1815-12-10
            2,Grace,Hopper,1906-12-09
            """;

        var people = _parser.Parse(csv);

        Assert.Collection(
            people,
            person => Assert.Equal(
                new Person(1, "Ada", "Lovelace", new DateOnly(1815, 12, 10)),
                person),
            person => Assert.Equal(
                new Person(2, "Grace", "Hopper", new DateOnly(1906, 12, 9)),
                person));
    }

    [Fact]
    public void Parse_HeaderOnly_ReturnsNoPeople()
    {
        var people = _parser.Parse("id,first name,last name,dob");

        Assert.Empty(people);
    }

    [Theory]
    [InlineData("")]
    [InlineData("identifier,first name,last name,dob")]
    [InlineData("id,last name,first name,dob")]
    public void Parse_InvalidHeader_ReportsExpectedHeader(string csv)
    {
        var exception = Assert.Throws<FormatException>(() => _parser.Parse(csv));

        Assert.Contains("header", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id,first name,last name,dob", exception.Message);
    }

    [Fact]
    public void Parse_RowWithWrongFieldCount_ReportsLineAndValue()
    {
        const string csv = """
            id,first name,last name,dob
            1,Ada,Lovelace
            """;

        var exception = Assert.Throws<FormatException>(() => _parser.Parse(csv));

        Assert.Contains("row 2", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expected 4 fields", exception.Message);
        Assert.Contains("1,Ada,Lovelace", exception.Message);
    }

    [Fact]
    public void Parse_InvalidIdentifier_ReportsLineAndValue()
    {
        const string csv = """
            id,first name,last name,dob
            nope,Ada,Lovelace,1815-12-10
            """;

        var exception = Assert.Throws<FormatException>(() => _parser.Parse(csv));

        Assert.Contains("row 2", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("identifier", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("nope", exception.Message);
    }

    [Fact]
    public void Parse_InvalidDate_SkipsRow()
    {
        const string csv = """
            id,first name,last name,dob
            1,Ada,Lovelace,1815/12/10
            2,Grace,Hopper,1906-12-09
            """;

        var people = _parser.Parse(csv);

        var person = Assert.Single(people);
        Assert.Equal(new Person(2, "Grace", "Hopper", new DateOnly(1906, 12, 9)), person);
    }

    [Theory]
    [InlineData("1,,Lovelace,1815-12-10")]
    [InlineData("1,Ada,,1815-12-10")]
    public void Parse_EmptyName_ReportsLineAndNameRequirement(string row)
    {
        var csv = $"id,first name,last name,dob{Environment.NewLine}{row}";

        var exception = Assert.Throws<FormatException>(() => _parser.Parse(csv));

        Assert.Contains("row 2", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("first name and last name", exception.Message);
    }
}

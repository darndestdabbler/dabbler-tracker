using CsvParser.Model;

namespace CsvParser.Tests;

public class PersonTests
{
    [Fact]
    public void Constructor_ExposesProvidedValues()
    {
        var dateOfBirth = new DateOnly(1990, 5, 17);

        var person = new Person(42, "Ada", "Lovelace", dateOfBirth);

        Assert.Equal(42, person.Id);
        Assert.Equal("Ada", person.FirstName);
        Assert.Equal("Lovelace", person.LastName);
        Assert.Equal(dateOfBirth, person.DateOfBirth);
    }

    [Theory]
    [MemberData(nameof(DateOfBirthBoundaries))]
    public void Constructor_AcceptsDateOfBirthBoundary(DateOnly dateOfBirth)
    {
        var person = new Person(1, "First", "Last", dateOfBirth);

        Assert.Equal(dateOfBirth, person.DateOfBirth);
    }

    public static TheoryData<DateOnly> DateOfBirthBoundaries => new()
    {
        DateOnly.MinValue,
        DateOnly.MaxValue
    };
}

namespace CsvParser.Model;

public sealed record Person(int Id, string FirstName, string LastName, DateOnly DateOfBirth);

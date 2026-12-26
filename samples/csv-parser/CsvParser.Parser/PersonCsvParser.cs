using System.Globalization;
using CsvParser.Model;

namespace CsvParser.Parser;

public sealed class PersonCsvParser
{
    private static readonly string[] ExpectedHeader =
    [
        "id",
        "first name",
        "last name",
        "dob"
    ];

    public IReadOnlyList<Person> Parse(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);

        using var reader = new StringReader(csv);
        var header = reader.ReadLine()
            ?? throw new FormatException("CSV input is empty; expected header: id,first name,last name,dob.");

        var headerFields = header.TrimStart('\uFEFF').Split(',');
        if (!headerFields.SequenceEqual(ExpectedHeader, StringComparer.OrdinalIgnoreCase))
        {
            throw new FormatException(
                $"Invalid CSV header '{header}'. Expected: id,first name,last name,dob.");
        }

        var people = new List<Person>();
        var lineNumber = 1;
        while (reader.ReadLine() is { } row)
        {
            lineNumber++;
            var fields = row.Split(',');
            if (fields.Length != ExpectedHeader.Length)
            {
                throw new FormatException(
                    $"Malformed CSV row {lineNumber}: expected 4 fields but found {fields.Length} in '{row}'.");
            }

            if (!int.TryParse(fields[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                throw new FormatException(
                    $"Malformed CSV row {lineNumber}: invalid identifier '{fields[0]}' in '{row}'.");
            }

            if (!DateOnly.TryParseExact(
                    fields[3].Trim(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var dateOfBirth))
            {
                continue;
            }

            var firstName = fields[1].Trim();
            var lastName = fields[2].Trim();
            if (firstName.Length == 0 || lastName.Length == 0)
            {
                throw new FormatException(
                    $"Malformed CSV row {lineNumber}: first name and last name must not be empty in '{row}'.");
            }

            people.Add(new Person(id, firstName, lastName, dateOfBirth));
        }

        return people;
    }
}

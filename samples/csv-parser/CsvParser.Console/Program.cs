using System.Globalization;
using CsvParser.Parser;

public static class Program
{
    public static int Main(string[] args)
    {
        return Run(args, Console.Out, Console.Error);
    }

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length != 1)
        {
            return Fail(error, "Expected exactly one argument: the path to a CSV file.");
        }

        string csv;
        try
        {
            csv = File.ReadAllText(args[0]);
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or NotSupportedException)
        {
            return Fail(error, $"Could not read '{args[0]}': {exception.Message}");
        }

        try
        {
            var people = new PersonCsvParser().Parse(csv);
            foreach (var person in people)
            {
                output.WriteLine(
                    $"{person.Id}: {person.FirstName} {person.LastName} ({person.DateOfBirth.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})");
            }
        }
        catch (FormatException exception)
        {
            return Fail(error, $"Could not parse '{args[0]}': {exception.Message}");
        }

        return 0;
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine(message);
        return 1;
    }
}

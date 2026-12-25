namespace CsvParser.Tests;

public class ProgramTests
{
    [Fact]
    public void Run_ValidFile_WritesOneLinePerPerson()
    {
        var filePath = WriteTemporaryFile("""
            id,first name,last name,dob
            1,Ada,Lovelace,1815-12-10
            2,Grace,Hopper,1906-12-09
            """);

        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();

            var exitCode = Program.Run([filePath], output, error);

            Assert.Equal(0, exitCode);
            Assert.Equal(
                $"""
                1: Ada Lovelace (1815-12-10)
                2: Grace Hopper (1906-12-09)

                """,
                output.ToString());
            Assert.Empty(error.ToString());
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Theory]
    [InlineData]
    [InlineData("one.csv", "two.csv")]
    public void Run_WrongArgumentCount_ReportsUsage(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = Program.Run(args, output, error);

        Assert.NotEqual(0, exitCode);
        Assert.Empty(output.ToString());
        Assert.Contains("exactly one argument", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Run_MissingFile_ReportsReadFailure()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = Program.Run([filePath], output, error);

        Assert.NotEqual(0, exitCode);
        Assert.Empty(output.ToString());
        Assert.Contains("Could not read", error.ToString());
        Assert.Contains(filePath, error.ToString());
    }

    [Fact]
    public void Run_InvalidCsv_ReportsParseFailure()
    {
        var filePath = WriteTemporaryFile("wrong,header");

        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();

            var exitCode = Program.Run([filePath], output, error);

            Assert.NotEqual(0, exitCode);
            Assert.Empty(output.ToString());
            Assert.Contains("Could not parse", error.ToString());
            Assert.Contains("header", error.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    private static string WriteTemporaryFile(string contents)
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        File.WriteAllText(filePath, contents);
        return filePath;
    }
}

namespace Architecture.Tests;

internal static class SourceTree
{
    internal static string Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
        {
            var source = Path.Combine(directory.FullName, "src");
            if (File.Exists(Path.Combine(source, "Domain", "Domain.csproj")))
                return source;
        }

        throw new DirectoryNotFoundException("Could not locate the solution source directory.");
    }
}

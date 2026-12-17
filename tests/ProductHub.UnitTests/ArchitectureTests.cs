using ProductHub.Application.Content;
using ProductHub.Domain.Content;

namespace ProductHub.UnitTests;

public sealed class ArchitectureTests
{
    [Fact]
    public void InnerAssemblies_KeepProviderAndTransportDependenciesOutside()
    {
        var domain = typeof(ContentDraft).Assembly.GetReferencedAssemblies();
        var application = typeof(ContentGenerationService).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(domain, reference =>
            reference.Name!.StartsWith("ProductHub.", StringComparison.Ordinal));
        Assert.DoesNotContain(domain.Concat(application), reference => reference.Name is { } name &&
            (name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.Extensions.AI", StringComparison.Ordinal)
                || name is "Microsoft.Data.SqlClient" or "OllamaSharp" or "ProductHub.Api" or "ProductHub.Infrastructure"));
    }

    [Fact]
    public void HttpAndHostedAdapters_UseApplicationContracts()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ProductHub.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var api = Path.Combine(directory.FullName, "src", "ProductHub.Api");
        foreach (var folder in new[] { "Controllers", "Services" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(api, folder), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("ProductHub.Infrastructure.", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.EntityFrameworkCore", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.Data.SqlClient", source, StringComparison.Ordinal);
        }
    }
}

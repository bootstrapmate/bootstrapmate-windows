using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace BootstrapMate.Core.Tests;

/// <summary>The shipped baseline configuration is generic and works for anyone.</summary>
public class BaselineConfigurationTests
{
    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BootstrapMate.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return directory.FullName;
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root(), .. path]));

    [Fact]
    public void TheBaselineManifestInstallsNothing()
    {
        using var manifest = JsonDocument.Parse(Read("examples", "baseline", "manifest.json"));

        Assert.Equal(["setupassistant", "userland"],
            manifest.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.All(manifest.RootElement.EnumerateObject(), p => Assert.Equal(0, p.Value.GetArrayLength()));
    }

    [Fact]
    public void ThePolicyTemplateShowsEverySettingAndSetsOnlyTheManifestUrl()
    {
        XNamespace admx = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
        var settings = XDocument.Parse(Read("resources", "BootstrapMate.admx"))
            .Descendants(admx + "policy")
            .Select(p => (string)p.Attribute("name")!)
            .ToList();
        var lines = Read("examples", "baseline", "policy.reg")
            .Split('\n').Select(l => l.Trim()).ToList();

        foreach (var setting in settings)
            Assert.Contains(lines, l => l.TrimStart(';').StartsWith($"\"{setting}\"=", StringComparison.Ordinal));

        Assert.Equal("Windows Registry Editor Version 5.00", lines[0]);
        Assert.Equal([@"[HKEY_LOCAL_MACHINE\SOFTWARE\Policies\BootstrapMate]"],
            lines.Where(l => l.StartsWith('[')));
        Assert.Equal(["\"ManifestUrl\"=\"https://example.com/bootstrap/management.json\""],
            lines.Where(l => l.StartsWith('"')));
    }

    [Fact]
    public void NoStorageAccountAddressIsShipped()
    {
        string[] skipped = [".git", ".worktrees", "bin", "obj", "publish", "release", "dist"];
        var root = Root();

        var found = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file))
            .Where(file => !file.Split(Path.DirectorySeparatorChar).SkipLast(1).Any(skipped.Contains))
            .Where(file => Regex.IsMatch(file, @"\.(cs|wxs|ps1|md|json|ya?ml|admx|adml|reg|xaml|csproj|wixproj)$"))
            .Where(file => Regex.IsMatch(File.ReadAllText(Path.Combine(root, file)),
                @"https://[a-z0-9]+\.blob\.core\.windows\.net"))
            .ToList();

        Assert.Empty(found);
    }
}

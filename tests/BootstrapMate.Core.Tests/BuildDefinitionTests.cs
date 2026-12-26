using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace BootstrapMate.Core.Tests;

/// <summary>Checks on the installer and build files that no compiled code covers.</summary>
public class BuildDefinitionTests
{
    private static readonly XNamespace Wix = "http://wixtoolset.org/schemas/v4/wxs";

    private static string Read(params string[] path)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BootstrapMate.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine([directory.FullName, .. path]));
    }

    private static XDocument Product() => XDocument.Parse(Read("installer", "Product.wxs"));

    [Fact]
    public void TheInstallerDoesNotClaimASuccessfulRun()
    {
        Assert.DoesNotContain(Product().Descendants(Wix + "RegistryValue"),
            value => (string?)value.Attribute("Name") == "LastRunVersion");
    }

    [Fact]
    public void UninstallRemovesTheRunMarkerAndAnUpgradeKeepsItsOwnRules()
    {
        var product = Product();
        var command = (string?)product.Descendants(Wix + "SetProperty")
            .SingleOrDefault(p => (string?)p.Attribute("Id") == "RemoveLastRunVersion")?.Attribute("Value");
        var condition = (string?)product.Descendants(Wix + "Custom")
            .SingleOrDefault(c => (string?)c.Attribute("Action") == "RemoveLastRunVersion")?.Attribute("Condition");

        Assert.Contains("/v LastRunVersion", command);
        Assert.Equal("REMOVE=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", condition);
    }

    // The run writes its own build stamp as LastRunVersion, so it has to be the
    // stamp the MSI and the release tag carry.
    [Theory]
    [InlineData(".github", "workflows", "release.yml")]
    [InlineData(".github", "workflows", "ci.yml")]
    public void EveryPublishInAWorkflowIsStampedWithTheMsiVersion(string a, string b, string c)
    {
        var publishes = Regex.Matches(Read(a, b, c), @"dotnet publish (?:.*\r?\n)*?\s*--verbosity \S+(?:\r?\n\s*-p:\S+)*");

        Assert.Equal(2, publishes.Count);
        Assert.All(publishes, publish => Assert.Contains("-p:BuildTimestamp=", publish.Value));
    }

    [Fact]
    public void BuildScriptStampsBothPublishes()
    {
        Assert.Equal(2, Regex.Matches(Read("build.ps1"), "-p:BuildTimestamp=").Count);
    }
}

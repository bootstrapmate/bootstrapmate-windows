using System.Text.RegularExpressions;
using System.Xml.Linq;
using BootstrapMate.Core;
using Xunit;

namespace BootstrapMate.Core.Tests;

/// <summary>A run installs only from a manifest someone configured.</summary>
public class ManifestRequirementTests
{
    private static string Read(params string[] path)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BootstrapMate.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine([directory.FullName, .. path]));
    }

    [Fact]
    public void NothingConfiguredMeansNoManifest()
    {
        ConfigManager.Instance.ReloadSettings();

        // A test machine may have a real setting; only the unconfigured case is checked.
        if (ConfigManager.Instance.ManifestUrlSource == ConfigManager.ConfigSource.Default)
            Assert.Null(ConfigManager.Instance.GetEffectiveManifestUrl());
    }

    [Fact]
    public void TheInstallerConfiguresNoManifest()
    {
        XNamespace wix = "http://wixtoolset.org/schemas/v4/wxs";
        var product = XDocument.Parse(Read("installer", "Product.wxs"));

        Assert.DoesNotContain(product.Descendants(wix + "RegistryValue"),
            value => (string?)value.Attribute("Name") == "ManifestUrl");
    }

    [Theory]
    [InlineData("src", "BootstrapMate.Core", "BootstrapMateConstants.cs")]
    [InlineData("src", "BootstrapMate.Core", "ConfigManager.cs")]
    public void NoManifestAddressIsBuiltIn(string a, string b, string c)
    {
        Assert.DoesNotMatch(@"https?://[^""\s]+\.(json|ya?ml)", Read(a, b, c));
    }

    [Fact]
    public void EveryUnconfiguredPathSaysSoAndFails()
    {
        var program = Read("Program.cs");

        // Once for a run with no arguments, once for one with switches only.
        Assert.Equal(2, Regex.Matches(program,
            @"Logger\.Error\(ManifestRequirement\.MissingMessage\);\s*return ExitFailure;").Count);
    }

    [Fact]
    public void TheMessageNamesTheSettingWhereToSetItAndTheBaseline()
    {
        var message = ManifestRequirement.MissingMessage;

        Assert.StartsWith("No manifest URL configured", message);
        Assert.Contains("ManifestUrl", message);
        Assert.Contains(@"HKLM\SOFTWARE\Policies\BootstrapMate", message);
        Assert.Contains(@"HKLM\SOFTWARE\BootstrapMate\Settings", message);
        Assert.Contains("--url", message);
        Assert.Contains("/examples/baseline", message);
    }
}

using System.Text.Json;
using BootstrapMate.Core;
using Xunit;

namespace BootstrapMate.Core.Tests;

public class ManifestYamlTests
{
    private static JsonElement FirstItem(string fields)
    {
        var yaml = "setupassistant:\n  - name: Tool\n" + fields;
        using var doc = JsonDocument.Parse(ManifestYaml.ToJson(yaml));
        return doc.RootElement.GetProperty("setupassistant")[0].Clone();
    }

    [Theory]
    [InlineData("false", JsonValueKind.False)]
    [InlineData("False", JsonValueKind.False)]
    [InlineData("true", JsonValueKind.True)]
    public void BooleanFieldsBecomeJsonBooleans(string value, JsonValueKind expected)
    {
        var item = FirstItem($"    baseline: {value}\n    allowUnsigned: {value}\n    ignoreChecksums: {value}\n");

        Assert.Equal(expected, item.GetProperty("baseline").ValueKind);
        Assert.Equal(expected, item.GetProperty("allowUnsigned").ValueKind);
        Assert.Equal(expected, item.GetProperty("ignoreChecksums").ValueKind);
    }

    [Fact]
    public void BaselineFalseLeavesTheItemOutOfABaselineRun()
    {
        Assert.False(Preflight.RunsInBaseline(FirstItem("    baseline: false\n")));
    }

    [Fact]
    public void QuotedBooleanStaysAStringAsInJson()
    {
        var item = FirstItem("    allowUnsigned: \"true\"\n");

        Assert.Equal(JsonValueKind.String, item.GetProperty("allowUnsigned").ValueKind);
    }

    [Fact]
    public void OtherScalarsStayStrings()
    {
        var item = FirstItem("    version: 1.0\n    arguments:\n      - true\n      - 1\n");

        Assert.Equal("1.0", item.GetProperty("version").GetString());
        Assert.Equal("true", item.GetProperty("arguments")[0].GetString());
        Assert.Equal("1", item.GetProperty("arguments")[1].GetString());
    }
}

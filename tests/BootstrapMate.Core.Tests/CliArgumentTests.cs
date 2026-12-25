using BootstrapMate.Core;
using Xunit;

namespace BootstrapMate.Core.Tests;

public class CliArgumentTests
{
    [Fact]
    public void AnAbsentNoDialogSwitchKeepsTheConfiguredValue()
    {
        var config = ConfigManager.Instance.Config;
        var original = config.NoDialog;
        try
        {
            config.NoDialog = true;

            ConfigManager.Instance.ApplyCliArguments(noDialog: false);

            Assert.True(config.NoDialog);
        }
        finally
        {
            config.NoDialog = original;
        }
    }
}

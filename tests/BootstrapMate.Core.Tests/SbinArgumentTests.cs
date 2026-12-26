using System.Runtime.InteropServices;
using BootstrapMate.Core;
using Xunit;

namespace BootstrapMate.Core.Tests;

public class SbinArgumentTests
{
    [DllImport("shell32.dll", SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    // What sbin-installer receives: Windows splits the command line, not the caller.
    private static string[] Split(string arguments)
    {
        var argv = CommandLineToArgvW("installer.exe " + arguments, out var count);
        try
        {
            return Enumerable.Range(1, count - 1)
                .Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!)
                .ToArray();
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData(@"C:\Tools", @"C:\Tools")]
    [InlineData(@"C:\Program Files\Example", @"C:\Program Files\Example")]
    [InlineData(@"D:\My Apps\", @"D:\My Apps\")]
    // A manifest that already quoted the value to work around the split.
    [InlineData("\"C:\\Program Files\\Example\"", @"C:\Program Files\Example")]
    public void TheTargetArrivesAsOneArgument(string target, string received)
    {
        var argv = Split(InstallerRouting.SbinArguments(@"C:\cache dir\a.pkg", target, ["--verbose"]));

        Assert.Equal(["--pkg", @"C:\cache dir\a.pkg", "--target", received, "--verbose"], argv);
    }
}

namespace BootstrapMate.Core;

/// <summary>
/// There is no default manifest: a run installs only what a manifest someone
/// configured lists.
/// </summary>
public static class ManifestRequirement
{
    public const string MissingMessage =
        "No manifest URL configured, so nothing was installed. Set ManifestUrl by policy " +
        @"(HKLM\SOFTWARE\Policies\BootstrapMate) or machine settings " +
        @"(HKLM\SOFTWARE\BootstrapMate\Settings), or pass --url <url>. A baseline configuration " +
        "to start from: https://github.com/bootstrapmate/bootstrapmate-windows/tree/main/examples/baseline";
}

# Manifests

A manifest is the document BootstrapMate downloads and runs. It lists the packages and scripts
to install, which phase each belongs to, and optionally the preflight scripts that decide
whether and how the run goes ahead. This page covers the formats the parser accepts, how the
manifest is fetched and authenticated, and how to check one before you point a fleet at it.

This is not a Munki or Cimian manifest. See the [Glossary](Glossary) for the distinction.

## What is in one

The document is an object with up to three keys, `preflight`, `setupassistant` and `userland`,
each an array of item objects. Everything else at the top level is ignored. Each item names a
file to download, where from, and how to install it. Every key the parser reads is listed in
the [Manifest Reference](Manifest-Reference).

```json
{
  "setupassistant": [
    {
      "name": "Management Agent",
      "url": "https://example.com/bootstrap/packages/ManagementAgent.msi",
      "file": "ManagementAgent.msi",
      "type": "msi",
      "hash": "sha256:0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0"
    }
  ],
  "userland": []
}
```

## JSON or YAML

Both work. The parser decides which by two tests, in order:

1. The URL path, with anything from the first `?` or `#` stripped, ends in `.yaml` or `.yml`.
2. Otherwise, the first non-whitespace character of the content is neither `{` nor `[`.

If either test says YAML, the content is converted to JSON and parsed from there, and the log
records `Detected YAML manifest format — converting to JSON` at Debug level. A YAML manifest
uses the same shape and key spellings. In a YAML manifest, write the `true`/`false` values of `baseline`, `allowUnsigned` and `ignoreChecksums` unquoted; releases up to v2026.10.28.1730 ignore them in YAML.

Serving a JSON manifest from a URL that ends `.yaml` fails to parse. Serving YAML from a URL
with no extension works, because of the content test.

## Hosting and fetching

Host the manifest over HTTPS at a stable URL. The URL comes from, in increasing precedence: the
value compiled into the binary, `ManifestUrl` under `HKLM\SOFTWARE\BootstrapMate\Settings`,
`ManifestUrl` under `HKLM\SOFTWARE\Policies\BootstrapMate`, or `--url`. See
[Preferences](Preferences) and the [Command Line Reference](Command-Line-Reference).

The fetch is an HTTPS GET with `User-Agent: BootstrapMate/{version}` and a timeout of
`NetworkTimeout` seconds (default 120). Redirects are followed. The manifest request is not
retried; a failure ends the run with exit code `1`.

Package downloads are separate requests, one per item, streamed to disk and retried on
transient failures. An item with a `hash` is checked against it before it runs. See
[Retries and Timeouts](Retries-and-Timeouts) and
[Security and Package Verification](Security-and-Package-Verification).

## Authentication

Authentication is the `AuthorizationHeader` setting, sent verbatim as the `Authorization`
header on the manifest request. It is stored in the protected
`HKLM\SOFTWARE\BootstrapMate\Secrets` key; deliver it by policy or the GUI. `--headers <value>`
sets it for one run.

The header is scoped to the manifest's host. A package download gets it only when its URL host
matches the manifest URL host, case-insensitively; otherwise it is withheld and the log records
`Authorization header withheld for cross-host download: {url}` at Debug level. Some public
object stores return 403 for a request carrying an `Authorization` header they cannot validate,
so host a private manifest and public packages accordingly. See
[Serving Manifests and Packages](Serving-Manifests-and-Packages).

## Sanity-checking a manifest

Check that it parses:

```powershell
Invoke-RestMethod https://example.com/bootstrap/bootstrapmate.json | ConvertTo-Json -Depth 5
```

Then check that every item has all four of `name`, `url`, `file` and `type`, that every
`preflight` item is `ps1`, and that every `hash` is a 64-digit SHA-256. To get a file's hash:

```powershell
(Get-FileHash .\ManagementAgent.msi -Algorithm SHA256).Hash.ToLower()
```

Then run it once on a test device:

```powershell
& 'C:\Program Files\BootstrapMate\managedbootstrapinstall.exe' --url https://example.com/bootstrap/bootstrapmate.json --verbose --no-dialog
```

Confirm the result with `--last-run`, the newest `bootstrap.log` under
`C:\ProgramData\ManagedBootstrap\logs\<date>\<time>\`, and the exit code: `0` clean, `2` with
failed packages. An empty `C:\ProgramData\ManagedBootstrap\cache` is the healthy state, because
a file is kept there only when its install failed.

The macOS build parses the same formats; see
https://github.com/bootstrapmate/bootstrapmate-macintosh/wiki/Manifests.

## See also

- [Manifest Reference](Manifest-Reference)
- [Preflight and Baseline](Preflight-and-Baseline)
- [Example Manifests](Example-Manifests)
- [Stages](Stages)
- [Serving Manifests and Packages](Serving-Manifests-and-Packages)

# Serving Manifests and Packages

BootstrapMate needs two things from your web host: one manifest document at a stable URL,
and every package the manifest names. This page covers what the client actually requires of
a host, what it does not enforce, and how to check a host before you point a fleet at it.

## The manifest URL

Set the URL once, in policy, rather than passing `--url` on every invocation. The MSI writes
the build's default URL to the machine settings key on every install and upgrade, so policy is
the place that holds. See [Preferences](Preferences). A single absolute URL is fetched per run.

Requirements the client imposes:

* **The URL must be absolute.** It is passed straight to `HttpClient`, and the host portion
  is parsed out and remembered for the `Authorization` scoping rule below. A URL that does
  not parse as absolute leaves that host unset, which disables the header for every package
  download in the run.
* **The response body must be the manifest itself.** It is read as a string and parsed
  directly. A login page, an HTML error page returned with a `200`, or a directory listing
  will fail to parse and the run will exit `1`.
* **The file extension decides the format**, before the content is examined. If the URL's
  path — with anything from the first `?` or `#` onwards stripped — ends in `.yaml` or
  `.yml`, the body is parsed as YAML. Otherwise, if the trimmed body's first character is
  neither `{` nor `[`, it is also parsed as YAML. Everything else is parsed as JSON. The
  response's `Content-Type` is never consulted, so serving `application/octet-stream` or
  `text/plain` is harmless, and serving JSON from a `.yaml` URL is not.

A query string is fine. If your host needs a signed URL, put the signature in the query and
the extension rule still works, because the query is stripped before the extension is
tested.

## Package URLs

Each manifest item carries its own absolute `url` and a `file` name. The `file` value — not
anything derived from the URL or from a `Content-Disposition` header — is the name the
download is written under inside `C:\ProgramData\ManagedBootstrap\cache`. Two items that
share a `file` value will overwrite each other, so keep them distinct.

A `4xx` response fails that item with `Download failed: {StatusCode}` and the run moves on to
the next one. A `5xx`, a `408`, a network error or a stalled transfer is retried, up to three
attempts in all. There is no size or content-type check. An item with a `hash` must match it;
see [Security and Package Verification](Security-and-Package-Verification).

Package URLs may point at a different host from the manifest. That works, with one
consequence, described next.

## Authentication

The only authentication mechanism is a single `AuthorizationHeader` value, sent verbatim as
the `Authorization` request header. There is no support for client certificates, for a
second header, for arbitrary custom headers, or for per-item credentials. Deliver the value by
policy or the GUI; it is stored in the protected `HKLM\SOFTWARE\BootstrapMate\Secrets` key.
`--headers <value>` sets it for a single run.

The header is attached to:

* the manifest request, always; and
* a package download **only** when the package URL's host equals the manifest URL's host,
  compared case-insensitively.

A package on any other host is fetched anonymously, and the run logs
`Authorization header withheld for cross-host download: {url}` at Debug level — so you will
only see it with `--verbose`. Plan around this: if your packages need authentication, serve
them from the same host as the manifest. If they are on a different host, that host must
either allow anonymous reads or carry its own authorisation inside the URL, such as a
pre-signed query string.

The reverse case bites too. Some object stores return `403 Forbidden` for a public object
requested with an `Authorization` header they cannot validate. That is the failure the
host-scoping rule prevents; if you see `Download failed: Forbidden` across a
fleet, check whether the packages are on the same host as the manifest and whether the
header is being attached when it should not be.

Every request carries `User-Agent: BootstrapMate/{version}`. Do not build access control on
that string, but do allow it through any user-agent filtering on the host.

## Redirects

Redirects are always followed. There is no setting to turn that off; a `FollowRedirects` value of
`1` in policy or settings is logged as ignored.

Two practical notes follow. First, a redirect that crosses hosts moves the request
off the manifest host; the `Authorization` header decision is made from the URL as written
in the manifest, not the final location. Second, `HttpClient` does not forward an
`Authorization` header across a redirect to a different origin, so an authenticated endpoint
that redirects elsewhere will not stay authenticated. Prefer serving content directly over
redirecting to it.

## HTTPS

Use HTTPS. The client does not require it — an `http://` URL is fetched without complaint —
but over plain HTTP the manifest, the packages and any `Authorization` header are exposed,
and substituting the manifest is equivalent to running code as SYSTEM on the device.

TLS validation is the platform's default: the machine trust store and schannel decide. The
tool does not pin certificates and does not relax validation, so a host presenting a
certificate the device does not trust will fail the download. That matters during
OOBE, when a device may not yet have received an internal root certificate — if you serve
from an internally-issued certificate, make sure it is trusted before BootstrapMate runs.

## Timeouts

The manifest request times out after `NetworkTimeout` seconds (default 120). A package download
has no overall timeout: it fails when no data arrives for `NetworkTimeout` seconds, or when one
attempt runs past 30 minutes, and is then retried. A large package on a slow link is fine as
long as data keeps arriving. See [Retries and Timeouts](Retries-and-Timeouts).

## Verifying a host

Run these from a machine that is representative of your fleet's network path — a device on
the provisioning VLAN, not an admin workstation.

Confirm the manifest is served with a `200` and note the content type and any redirect:

```
curl.exe -sSI https://example.com/bootstrap/bootstrapmate.json
```

Confirm the body is the document you expect and not a portal or an error page:

```
curl.exe -sS https://example.com/bootstrap/bootstrapmate.json
```

Confirm a JSON manifest parses, in PowerShell:

```powershell
Invoke-RestMethod -Uri https://example.com/bootstrap/bootstrapmate.json
```

Confirm each package URL answers, and that its size is what you expect:

```
curl.exe -sSI https://example.com/bootstrap/packages/Example-1.0.msi
```

If your host is authenticated, confirm it accepts the exact header value you configured, and
confirm the packages are reachable the way BootstrapMate will actually reach them:

```
curl.exe -sSI -H "Authorization: Bearer <token>" https://example.com/bootstrap/bootstrapmate.json
```

Then walk the checklist:

* The manifest URL is absolute and HTTPS.
* Its path extension matches the format of the body (`.yaml`/`.yml` for YAML, anything else
  for JSON).
* Every package URL in the manifest returns `200` on its own.
* Every item's `file` value is unique within the manifest.
* If a package host needs authentication, it is the same host as the manifest — otherwise
  the request will be anonymous.
* If the packages are public, the manifest host is the same host only if it is safe for the
  header to be sent there.
* The TLS certificate chains to a root the device trusts during OOBE.
* Nothing on the path (proxy, WAF, user-agent filter, conditional access) blocks
  `BootstrapMate/{version}`.
* No download goes `NetworkTimeout` seconds without data, or needs more than 30 minutes.
* Every item you want pinned carries the file's real SHA-256 as `hash`.
* Every `msi` and `exe` payload is Authenticode-signed, unless you have deliberately set
  `AllowUnsigned`; see
  [Security and Package Verification](Security-and-Package-Verification).

Then do the real check: run the tool once against the host with `--verbose` on a test
device, and read `--last-run` and the newest `bootstrap.log` under
`C:\ProgramData\ManagedBootstrap\logs`. Exit code `0` means every item installed or was
skipped; `2` means at least one failed. Anything left in `C:\ProgramData\ManagedBootstrap\cache`
is a failure kept for inspection. See [Command Line Reference](Command-Line-Reference#exit-codes).

## See also

* [Manifests](Manifests)
* [Manifest Reference](Manifest-Reference)
* [Preferences](Preferences)
* [Security and Package Verification](Security-and-Package-Verification)
* [Troubleshooting and Gotchas](Troubleshooting-and-Gotchas)

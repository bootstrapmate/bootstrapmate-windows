# Security and Package Verification

BootstrapMate downloads a document from a URL and installs whatever that document lists,
with a fully elevated token. This page states exactly which of those bytes are verified,
how, and what is trusted without being checked. Two independent checks exist: a SHA-256 pin from
the manifest, for any item, and Authenticode, for `msi` and `exe` installers.

## Threat model

Everything BootstrapMate acts on arrives over the network. The manifest comes from a URL
supplied by policy, by the registry, by a command-line switch, or from a URL compiled into
the binary. The manifest names package URLs, and those may point anywhere — there is no
requirement that they share a host with the manifest. Whoever can change the manifest
document, or serve a different response for a package URL, chooses what gets installed.
Whoever can change the manifest URL — which is a registry value under `HKLM` — chooses the
manifest.

The consequence of a successful substitution is total. BootstrapMate runs as Administrator
(and, under its normal deployment, as SYSTEM from a scheduled task), and it hands each
downloaded file to `msiexec`, to `powershell.exe -ExecutionPolicy Bypass -NoProfile`, to
`installer.exe`, to `choco`, or executes it directly — all inheriting that elevated token.
An attacker-supplied file is not sandboxed, sampled, or reviewed; it is executed. The two
checks below close parts of this. A `hash` makes "is this the exact file the manifest author
meant" answerable independently of the package host. Authenticode makes "did a publisher I trust
produce this binary" answerable independently of the manifest.

## Payload hashes

When an item carries `hash`, a SHA-256 hex digest optionally prefixed with `sha256:`, the
downloaded file must match it before it runs. This applies to every item type, preflight scripts
included. A mismatch fails the item with `Refusing to install {name}: SHA-256 mismatch: manifest
{want}, downloaded {got}`, and a `hash` that is not 64 hex digits fails it with `manifest hash is
not a SHA-256 hex digest`, because an author who wrote one meant to pin the payload.

An item without `hash` is not pinned. The log records its SHA-256 at Debug (`{name}: no manifest
hash - payload integrity not pinned (SHA-256 …)`) so it can be copied into the manifest. The hash
protects against a changed package host, not a changed manifest: whoever controls the manifest
controls the hash too.



## Authenticode

Downloaded installers of type `msi` and `exe` are checked with Authenticode before they are
executed.

`SignatureVerifier.VerifyFile` P/Invokes `WinVerifyTrust` with the
`WINTRUST_ACTION_GENERIC_VERIFY_V2` action GUID
(`{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}`), `WTD_UI_NONE`, `WTD_CHOICE_FILE` and
`WTD_SAFER_FLAG`. A non-zero result means the file is unsigned, tampered with, or does not
chain to a trusted root, and yields the status `Untrusted` with the detail
`WinVerifyTrust=0x{hr:X8}`.

If the trust check passes and an expected publisher is configured, the signer certificate's
subject is read with `X509Certificate.CreateFromSignedFile`, the `CN=` value is extracted
(falling back to the whole subject if no CN is present), and the expected value must appear
inside it, compared case-insensitively. This is a substring test, not an exact compare —
`Example` matches `Example Corporation`. A failure yields the status `PublisherMismatch`.

The result is then turned into a decision:

| Status | `AllowUnsigned` off | `AllowUnsigned` on |
|---|---|---|
| `Trusted` | Allow | Allow |
| `Untrusted` | Deny | Allow, with a warning in the log |
| `PublisherMismatch` | Deny | **Deny** |

A publisher mismatch is never bypassed. `AllowUnsigned` covers only the missing-or-untrusted
case; an explicit mismatch is treated as a tampering signal.

On a deny the run logs `Signature check failed for {file}: {reason}` and
`Refusing to install {file} — {reason}`, then fails the item with
`Refusing to install {file}: signature verification failed`. The downloaded file is kept in
`C:\ProgramData\ManagedBootstrap\cache` for inspection, the run continues to the next item, and
it exits `2` at the end. See [Command Line Reference](Command-Line-Reference#exit-codes).

### Configuring the gate

Three settings control it, all documented in [Preferences](Preferences):

* `VerifyPackageSignatures` — enabled by default. Setting it to `0` skips verification
  entirely for every item.
* `ExpectedPublisher` — when set, requires the signer to contain this string.
* `AllowUnsigned` — permits an untrusted or unsigned installer.

A manifest item may override the last two per item with its own `expectedPublisher` and
`allowUnsigned` fields; see [Manifest Reference](Manifest-Reference). An item-level
`allowUnsigned: true` therefore weakens a machine-wide policy for that one item, which is
worth knowing if you treat the manifest as less trusted than your policy.

## What is not verified

**Revocation is deliberately not checked.** The verifier passes `WTD_REVOKE_NONE`. The
source records the reason: BootstrapMate runs during OOBE (out-of-box experience) and the
Autopilot ESP (Enrollment Status Page), where networking is often unavailable, and an online
OCSP or CRL lookup would add latency and could hard-fail a valid installer when the
revocation endpoint is unreachable. The chain to a trusted root is still verified. A
certificate that has been revoked but not expired will still pass.

**Items without a `hash` are not pinned.** Add one to every item whose host you do not fully
trust.

**Only `msi` and `exe` are Authenticode-gated.** Items of type `ps1`/`powershell`, `nupkg` and
`pkg` have no signature check, so for them `hash` is the only integrity check:

* A `ps1` item is run as `powershell.exe -ExecutionPolicy Bypass -NoProfile -File`, so the
  machine's execution policy does not constrain it either.
* A `nupkg` item goes to sbin-installer, or falls back to Chocolatey. Chocolatey verifies the
  checksums of what the package downloads, unless the item sets `"ignoreChecksums": true`,
  which logs a warning.
* A `pkg` item goes to sbin-installer, whose own verification behaviour is outside this
  tool.

This is the boundary to hold in mind: for MSI and EXE, provenance is checked and the manifest is
only trusted to *choose* an installer. For scripts and the two package formats, the manifest is
trusted completely; with a `hash` it pins the exact bytes, and without one the bytes at that URL
are run with SYSTEM privileges, unexamined.

**The manifest itself is not verified.** It is fetched over HTTP(S) and parsed. There is no
signature over the manifest document, no pinning of its host, and no validation beyond JSON
or YAML well-formedness.

## Transport

Use HTTPS for the manifest URL and for every package URL. Nothing in the tool requires it:
the URL is passed to `HttpClient` as given, and an `http://` URL is fetched without
complaint. Over plain HTTP, both the manifest and any `Authorization` header attached to
that request travel in the clear, and any network position between the device and the host
can substitute the manifest — which, for the unsigned item types above, is equivalent to
remote code execution as SYSTEM.

TLS trust is the platform's: certificate validation follows the machine's trust store and
schannel defaults, and the tool neither pins a certificate nor relaxes validation. Requests
carry `User-Agent: BootstrapMate/{version}`.

Redirects are followed. See [Serving Manifests and Packages](Serving-Manifests-and-Packages).

## The credential

The `AuthorizationHeader` value is sent verbatim as the `Authorization` header on the
manifest request, and on a package download **only when the package URL's host matches the
manifest URL's host**, compared case-insensitively. Anything hosted elsewhere is fetched
without it and the run logs `Authorization header withheld for cross-host download: {url}`
at Debug level.

That scoping is a security property, not an optimisation: it stops an org credential being
handed to whatever third-party host a manifest entry happens to name. Keep it in mind when
you split a manifest and its payloads across hosts — an authenticated package host that is
not the manifest host will receive anonymous requests and reject them.

The header is stored in `HKLM\SOFTWARE\BootstrapMate\Secrets`, which only SYSTEM and
Administrators can read. A header delivered through the policy or settings key, both readable by
every user, is moved there by the next elevated run, and the readable copy is blanked. Until that
run, the policy copy is readable by any user, and Intune or Group Policy keeps its own record of
the value. BootstrapMate never writes a header to its logs, `session.json` or `last-run.json`, and
redacts `--headers` from every logged command line. `ReportingHeader` is stored the same way. See
[Preferences](Preferences#credential-headers).

Scope the token accordingly: read-only, to the paths that serve your manifest and packages, and
rotatable.

## The data directory

A SYSTEM run acts on what it finds in `C:\ProgramData\ManagedBootstrap`: cached installers, the
force file, its own records. `ProgramData` lets any user create files below it, so the folder
gets its own ACL from the MSI: owner SYSTEM, SYSTEM and Administrators full control, Users read,
not inherited. Before every elevated run BootstrapMate resets that ACL, deletes any link in place
of the folder, and removes every link and every entry a non-administrator owns below it. Under
`logs\`, entries that are not links are kept and re-owned instead, since logs are only read. Each removal is logged as a
warning starting `Data directory:`.

## See also

* [Preferences](Preferences)
* [Serving Manifests and Packages](Serving-Manifests-and-Packages)
* [Manifest Reference](Manifest-Reference)
* [Item Types](Item-Types)
* [Troubleshooting and Gotchas](Troubleshooting-and-Gotchas)

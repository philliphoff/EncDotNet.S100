# Generic Local Add-in Discovery, Consent, and Lifecycle (#1999)

Status: **Accepted and implemented** — closes [#1999](https://github.com/philliphoff/EncDotNet.S100/issues/1999), building on [AIS tracking and add-ins](ais-tracking-and-addins.md).

## 1. Goals

1. **Capability-agnostic host infrastructure:** Move add-in discovery, trust,
   fingerprinting, secret scoping, and process lifecycle out of AIS-specific
   code into `EncDotNet.S100.Addins.Host` (`AddinHostManager`, `IAddinTrustStore`,
   `IAddinVerifier`, `AddinFingerprint`, `AddinSecretScope`) and generic Viewer
   settings (`ViewerSettings.Addins`, `Settings → Add-ins`).
2. **Identify without executing:** Require every drop-in `addin.json` to declare
   its identity, version, offered services (`capabilities`), command, and
   configuration/secret options statically so hosts know what an add-in provides
   and what it asks for before launching a process.
3. **Explicit opt-in trust with integrity checks:** Discovering an add-in only
   lists it. A local add-in cannot run until the user reviews and allows its
   exact path and SHA-256 fingerprint. Any file change invalidates approval until
   re-reviewed.
4. **Lazy, lease-based process instantiation:** Allowing an add-in never starts
   it eagerly at app launch. Capability consumers acquire a reference-counted
   `IAddinLease` only while their feature is active (for example, while the AIS
   map layer is loaded and the input is on). Multi-capability add-ins share one
   process; releasing the last lease shuts the process down cleanly.
5. **Secret and environment isolation:** Child processes start with a scrubbed
   OS/runtime environment allowlist (no inherited API keys or host credentials),
   a dedicated writable `S100_ADDIN_DATA_DIR` outside their hashed install
   folder, strict `addin.<id>.<option>` secret-store scoping, and deterministic
   `S100_ADDIN_<ID>_<OPTION>` environment variable overrides.
6. **Signing-ready seam (deferred):** `IAddinVerifier` currently reports every
   add-in as `Unverified` (shown as `"Not verified"` or `"<Publisher> (not verified)"`),
   providing a clean hook for cryptographic code/manifest signing later without
   changing the manifest or trust store schema.

## 2. Static `addin.json` Contract

Required fields:

- `id`: safe identifier (`[A-Za-z0-9._-]`, no `..`).
- `version`: semantic version string shown during review.
- `executable`: command name or path relative to `addin.json`.
- `capabilities`: non-empty list of protocol service identifiers (for example
  `["ais.provider.v1"]`). `AddinDiscovery` rejects manifests without
  capabilities and filters strictly by exact capability match.

Optional fields:

- `protocolVersion` (defaults to `1`; unsupported versions are rejected before launch).
- `displayName`, `description`, `publisher`.
- `arguments`, `workingDirectory`.
- `options`: static option descriptors (`name`, `label`, `description`, `kind`,
  `required`, `choices`, `defaultValue`). Secret options cannot declare a
  `defaultValue`, and no option may default to a `sc-secret:` reference.
- `environment`: static environment variables passed to the process and shown
  in the review dialog (cannot override `S100_ADDIN_UDS_PATH` or
  `S100_ADDIN_DATA_DIR`).

At launch, `OutOfProcAddinHost` cross-checks `AddinHost.GetManifest` against
`addin.json` and rejects mismatched IDs, undeclared capabilities, or undeclared
secret options.

## 3. Fingerprinting, Trust Store, and Headless Use

- **Fingerprint (`AddinFingerprint`):** Deterministic SHA-256 over all regular
  files in the add-in folder (excluding transient artifacts such as
  `__pycache__`, `.DS_Store`, and `Thumbs.db`), plus external executable or
  rooted argument files outside the folder.
- **Trust store (`JsonAddinTrustStore`):** Persisted in `addins-trust.json`
  alongside `settings.json` (re-rooted under `--data-dir`). Stores `id`,
  canonical `manifestPath`, resolved `executable`, `contentHash`, `version`,
  `capabilities`, `decision` (`Allowed` or `Denied`), and `decidedAt`. Fails
  closed if missing or corrupt.
- **TOCTOU check:** `AddinHostManager.AcquireAsync` re-loads `addin.json` and
  recomputes the fingerprint immediately before spawning, refusing launch with
  `AddinNotTrustedException` if anything changed on disk.
- **Headless / automation runs:** Pre-seed `addins-trust.json` inside
  `--data-dir`, or pass `--allow-addin <id>` (repeatable) to authorize specific
  add-ins for that session only without writing to disk.

## 4. Viewer UX

- **Settings → Add-ins:** Lists every discovered add-in across all capabilities
  (including invalid manifests with their validation error), shows `"N need review"`
  on the category tab when unreviewed or changed add-ins exist, and offers
  **Review…**, **Details…**, **Revoke**, **Refresh**, and **Open add-ins folder**.
- **Shared Review dialog (`AddinReviewDialogView`):** Shows publisher (`Not verified`),
  version, identifier, services offered, exact program command, folder path,
  SHA-256 fingerprint, declared options/secrets, static environment variables,
  and a warning banner if files changed. Offers **Don't run** and **Run add-in**;
  neither is the default button.
- **Contextual AIS inputs:** Newly discovered AIS add-ins appear switched off
  with `"New add-in · not run yet"` and a **Review…** action (or
  `"Files changed · review again"` / `"Blocked · don't run"`). Toggling an
  unreviewed add-in on opens the Review dialog instead of starting it.

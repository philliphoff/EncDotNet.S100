# Protected data: system IDs and permits — UX decision note

> Status: **built**. D1–D11 and D17 on 2026-12-26, D12–D16 on 2026-12-27. Part of
> [#518](https://github.com/philliphoff/EncDotNet.S100/issues/518) (PR 5) and
> item 4 of [#1128](https://github.com/philliphoff/EncDotNet.S100/issues/1128).
> Mock: `protected-data-mock.html` (PNG renders alongside it). Follows
> [the Scheme administrators note](sa-trust-roots-ux.md), whose rows, dialogs and
> copy rules it reuses.

SoundCharts can open an exchange set protected under S-100 Edition 5.2.1
Part 15, but only with a hardware ID in the `S100_HARDWARE_ID` environment
variable and a permit inside the exchange set. This note decides how a user
gives SoundCharts a system ID and a permit, and what they see when a dataset
stays closed.

## 1. What Part 15 allows

These facts decide most of the design:

- **SoundCharts can't make up a system ID.** The manufacturer (OEM) assigns the
  hardware ID and encrypts it, with its manufacturer key, into a *user permit*
  (§15-7.3). Data servers make permits only for user permits from a manufacturer
  enrolled with the Scheme Administrator. No data server would accept a permit
  request for an ID that SoundCharts generated. The current placeholder offers to
  "generate one for this computer"; that offer goes.
- **Most users don't know their hardware ID.** By design it's "unknown to the
  Data Client" (§15-7.3.1). Users who have one are producers, testers and people
  whose equipment manufacturer gave it to them. The page has to say this plainly rather than
  leave others looking for a number they can't get.
- **A permit file isn't secret by itself.** Its cell keys are encrypted for one
  hardware ID (§15-7.4). The hardware ID and the manufacturer key are secret.
- **Expiry limits which datasets a permit covers, not when it can be used.** A
  permit opens datasets issued up to its expiry date, for as long as you keep it
  (§15-7.4.4).
- **A wrong hardware ID shows only when a dataset is decrypted.** Nothing can
  confirm an ID when it's typed.

## 2. Decisions

| # | Decision |
|---|---|
| D1 | The *System IDs* tab becomes **Protected data**, with two sections: **Systems** and **Permits**. Neither is any use without the other, so one empty state can explain both, and the page doesn't need a fifth tab. |
| D2 | **Add system…** takes a hardware ID, or a user permit with its manufacturer key. The manufacturer key is used once to recover the ID and then dropped. There's no *Generate*. |
| D3 | The hardware ID goes in the system's secret store and is **never shown again**: no reveal, copy or partial value. A row is recognised by the name the user gave it, and by its user permit when known. |
| D4 | The **user permit** is optional next to a hardware ID. It's what a customer sends to a data server, so its row has *Copy user permit*. It also lets SoundCharts skip permits made for other systems (§15-7.4.2). It's kept in settings. |
| D5 | If the computer has no secret store, *Add system…* is off and a banner says to use `S100_HARDWARE_ID`. SoundCharts never falls back to storing the ID in a file. |
| D6 | A system from `S100_HARDWARE_ID` shows as a read-only row with a `THIS RUN ONLY` badge, so it's clear why data opens. |
| D7 | **Add permit…** picks a `PERMIT.XML` and finds `PERMIT.SIGN` beside it. The dialog reports what's in the permit **before** it's added: who issued it, which root vouches for it, the products and dataset counts, and what has expired. |
| D8 | An unsigned, altered, malformed or untrusted permit **can't be added**. For an untrusted one the dialog offers *Scheme administrators…*. A permit for a system that isn't in the list can be added, with a warning, because users may receive the permit first. |
| D9 | SoundCharts keeps an exact copy of both files in its data folder and **authenticates them again each time it uses them**. Turning off a scheme administrator therefore turns off its permits, and editing the stored copy breaks it. |
| D9a | The certificate dates are checked as of **the day the permit was added**, not today (agreed 2026-12-26). Part 15 requires the permit to be verified "prior to installation" and sets no later check. The signature and the trusted root are still checked on each use. A permit whose certificate has already expired can't be added. |
| D10 | One row per permit file, newest first. Adding a renewed permit **keeps** the old one: it may still be what opens older editions. The library already prefers the newest permit that allows a dataset. |
| D11 | A permit inside an exchange set is used for that set and isn't added to the list. Closing the set forgets it. |
| D12 | Expiry is a warning, not an error. A row says *Expires in 12 days* in the last 30 days, then *Expired*, with a line saying it still opens the data it covers. The tab count shows a red `!` only when a permit can't be used at all. |
| D13 | Opening a set that needs an expiring permit shows **one** notification per permit per run. |
| D14 | The "skipped protected datasets" notification gets one action that goes where the problem is fixed (§5). |
| D15 | Adding a system or a permit, or turning on a scheme administrator, **doesn't reopen** sets by itself. If an open set has closed datasets that could now open, a notification offers *Open again*. This includes a set that opened nothing, for as long as SoundCharts runs, since adding its permit is what the user does next. |
| D16 | The inspector for an exchange set gets a *Protection* line: how many protected datasets are open, and why the rest aren't. Notifications go away; this doesn't. |
| D17 | No MCP tool reads or sets a system ID or permit. The ID and key fields are masked, and the `ui_*` test tools must not report their text. |

## 3. Layout of the tab

![The Protected data tab with two systems and three permits](protected-data-mock-1-default.png)

The empty state replaces both lists until there's a system or a permit:

![The empty state and the no-secret-store banner](protected-data-mock-2-empty.png)

### Systems

| Part | Content |
|---|---|
| Title | The name the user gave it |
| Badge | `THIS RUN ONLY` for the environment variable |
| Mono line | `User permit AD1DAD79 … 859868`, or nothing |
| Sub line | *Kept in {store} · added {date} · {n} permits* |
| Actions | *Copy user permit* (when known), *Rename…*, *Remove* |

### Permits

| Part | Content |
|---|---|
| Title | The data server's name from the header, else the file's name |
| Badges | `TEST` when it's anchored only by the test root |
| Status | *Expires in {n} days* (warning), *Expired* (muted), *Not trusted* or *Damaged* (destructive), *Other system* (warning) |
| Sub line | *S-101: 214 datasets, S-102: 12 · issued {date} · for {system}* |
| Actions | *View*, *Remove* |

*View* lists each dataset permit (dataset, product, edition or issue date,
expiry) with a filter box. It never shows encrypted keys.

When a permit's datasets expire on different dates, the row reports the earliest
that hasn't passed, and *Expired* only when all have.

## 4. Dialogs

![The Add system and Add permit dialogs](protected-data-mock-3-dialogs.png)

**Add system** has a choice at the top, *Hardware ID* or *User permit and
manufacturer key*, then the fields and a *Name* (suggested: the computer's name).

| Check | When | Result |
|---|---|---|
| Hardware ID isn't 32 hexadecimal digits | On typing | Error line, *Add* disabled |
| User permit isn't 46 characters, or its checksum is wrong | On typing | Error line, *Add* disabled |
| The hardware ID is already in the list | On *Add* | Error naming the row it matches |
| The secret store refuses it | On *Add* | Error line; nothing is saved |

The dialog says that SoundCharts can't check the ID until it opens a dataset.

**Add permit** opens a file picker first. If `PERMIT.SIGN` isn't in the same
folder, the dialog asks for it. Dropping a `PERMIT.XML` or `PERMIT.SIGN` on the map opens the
same dialog.

**Remove** always confirms, since undoing it needs the ID or the file.

## 5. When a dataset stays closed

![The notifications and the inspector's Protection line](protected-data-mock-4-closed.png)

| Problem | Action in the notification |
|---|---|
| No system ID | *Add system…* |
| No permit | *Add permit…* |
| Permit's issuer isn't trusted | *Scheme administrators…* |
| Permit is for another system | *Protected data…* |
| Wrong key | *Protected data…* |
| Expired, or for another edition | *Add permit…* |
| Unsigned or altered permit | None: ask the data server for a new one |
| Damaged file | None |

If a wrong key comes from an installed permit, the message names the system it
was tried with, when only one system can have been.

The expiry notification (D13) offers *Add permit…*. A notification with a button
stays for 20 seconds, and *Open again* stays until it's used, dismissed or no
longer applies. Once dismissed, it comes back only if another dataset may open.

## 6. Copy

| Key | Text |
|---|---|
| `Keys_Tab_ProtectedData` | Protected data |
| `Keys_ProtectedData_Intro` | Some charts are sold encrypted. To open them, SoundCharts needs a system ID and a permit made for that system. |
| `Keys_ProtectedData_EmptyTitle` | Nothing set up |
| `Keys_ProtectedData_EmptyBody` | Permits come from your chart supplier and are made for one system ID. SoundCharts can't create that ID: suppliers accept only IDs from manufacturers registered with the scheme administrator. |
| `Keys_Systems_Add` | Add system… |
| `Keys_Permits_Add` | Add permit… |
| `Keys_Permit_ExpiredLine` | Still opens datasets issued up to {0}. Newer ones need a renewed permit. |
| `Keys_Systems_NoStoreTitle` | This computer has nowhere safe to keep a system ID |
| `Keys_Systems_NoStoreBody` | SoundCharts won't save it in a plain file. Set the S100_HARDWARE_ID environment variable instead. |
| `Keys_AddSystem_CannotCheck` | SoundCharts can't check this until it opens a dataset. If it's wrong, protected data won't open. |
| `Keys_AddPermit_UntrustedFormat` | {0} isn't vouched for by a scheme administrator you trust. |
| `Keys_AddPermit_OtherSystem` | This permit is for a system that isn't in your list. It won't open anything until you add that system. |
| `ProtectedData_ReopenFormat` | {0} has protected datasets that may open now. |
| `ProtectedData_ExpiringTitle` | Permit expires soon |
| `ProtectedData_ExpiringFormat` | The permit from {0} expires on {1}. Data issued after that needs a renewed permit. |
| `ProtectedData_WrongKeyFormat` | The permit's key doesn't open this data. The system ID saved as {0} is probably wrong. |
| `ProtectedData_OpenCountFormat` | {0} of {1} protected datasets open |
| `ProtectedData_ClosedCountFormat` | {0} closed: {1} |

The messages for closed datasets (`ProtectedData_*`) stay as they are, except
that the two that tell the user to go to Settings lose that sentence once the
notification has the action.

## 7. What it needs underneath

1. A permit folder in `ViewerDataPaths`, so `--data-dir` isolates it.
2. `ProtectedDataKeyring` merges the installed permits with the set's own, and
   raises an event when systems or permits change.
3. `ProtectedSystemReference` gains the user permit.
4. For D9a: `TrustAnchorOptions` gains an optional verification time, used for
   the signer's certificate and its whole chain. Today both are checked against
   the current date. The default doesn't change, so `s100` and exchange-set
   badges behave as before. SoundCharts records when each permit was added.

It can be built in two pull requests: systems and permits (D1 to D11, D17), then
expiry, notification actions, *Open again* and the inspector line (D12 to D16).

## 8. Not included

- Refusing data that isn't signed by a trusted scheme administrator (#1128,
  item 3).
- Making permits or protected exchange sets (#843).
- S-63 permits for S-57 cells.
- Fetching permits from a data server online.

## 9. Questions

1. **Will SoundCharts enrol as a manufacturer** with the Scheme Administrator?
   Decided 2026-12-26: this design assumes it won't.
2. **When the data server's certificate expires, do its installed permits keep
   working?** Decided 2026-12-26: yes (D9a).
3. **One tab or two?** Open. Recommended: one, *Protected data* (D1). The
   alternative keeps *System IDs* and adds *Permits*.

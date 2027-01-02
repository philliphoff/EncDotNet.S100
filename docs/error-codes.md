# Error codes

SoundCharts and `s100` give some errors a code, such as `SND2102`. The code is
the same in every language and version, so you can search for it. This page
lists the codes with what each means, what causes it, and how to fix it.

In SoundCharts the code is under the message, with a **Help** link that opens
its entry here. In a notification, **Report** opens the **Report Feedback**
dialog with the code filled in. `s100` and the log files put it before the message, which is
always in English:

```text
SND2106: Protected dataset '101ZZ00MIXNW.000' is edition 2, but its permit is for edition 1.
```

A **technical reason** after a message comes from the part of the software that
failed. It's always in English, so include it when you report a problem.

If this page doesn't help, search the
[issues](https://github.com/philliphoff/EncDotNet.S100/issues) for the code, or
open a new one. What you post there is public: see [Privacy](privacy.md).

| Codes | Area |
|---|---|
| `SND1001` to `SND1013` | [Files](#files) |
| `SND2101` to `SND2109` | [Permits and protected data](#permits-and-protected-data) |
| `SND3001` to `SND3019` | [Connections](#connections) |
| `SND3101` to `SND3107` | [Add-ins](#add-ins) |
| `SND9001` | [Anything else](#anything-else) |

## Files

These are about opening and saving datasets, exchange sets, catalogues, routes
and lists. When a file in an exchange set can't be read, try getting the whole
set again first.

### SND1001

**The file or folder doesn't exist.**

- **Cause:** It was moved, renamed or deleted, or it's on a drive that isn't
  connected.
- **Fix:** Check the path, and connect the drive. Then open it again from where
  it is now.

### SND1002

**There's no permission to read or write the file.**

- **Cause:** Your account can't use the file or its folder, or the operating
  system hasn't given SoundCharts access to the folder. This isn't about a chart
  permit.
- **Fix:** Check the permissions of the file and folder, or save to another
  folder. On macOS, check **System Settings** > **Privacy & Security** > **Files
  & Folders**.

### SND1003

**The file couldn't be read or written.**

- **Cause:** The disk is full, another app is using the file, or the drive or
  network share stopped answering. The technical reason says which.
- **Fix:** Free some space, close the other app or reconnect the drive, and try
  again.

### SND1004

**The file is damaged or isn't in the format its name suggests.**

- **Cause:** The download or copy was cut short, or the file was renamed to an
  extension that belongs to another format. For a catalogue, the XML can't be
  read.
- **Fix:** Get the file again. If it still fails, send its publisher the
  technical reason. In SoundCharts, **Copy details** copies it.

### SND1005

**This S-104 file is missing or has an invalid 'values' at '/WaterLevel/WaterLevel.01'.**

- **Cause:** The dataset doesn't have something its product specification
  requires. Its producer's software wrote it wrongly, or for another edition.
- **Fix:** Look for a newer version of the dataset, or tell its producer. The
  message names what's missing.

### SND1006

**S-104 dataset uses data coding format 8, which is not yet supported.**

- **Cause:** The dataset is valid, but it uses a part of its product
  specification that SoundCharts and `s100` can't read yet.
- **Fix:** Update to the latest version. If it isn't supported there, open an
  issue and say which dataset you need.

### SND1007

**This uses something that isn't supported yet.**

- **Cause:** The file is in a known format, but it needs something SoundCharts
  and `s100` can't do yet, such as a compression method or a map projection. The
  technical reason names it.
- **Fix:** Update to the latest version, or get the data in another form.

### SND1008

**Unrecognized file type: .xyz**

- **Cause:** The file isn't in a format that SoundCharts and `s100` read, or it
  doesn't say which product it is. An encrypted file opened without its exchange
  set can give this too.
- **Fix:** Open the exchange set's folder or ZIP file instead of one file in it.
  With `s100`, name the product with `--spec` if you know it.

### SND1009

**No CATALOG.XML found in /charts/approaches.**

- **Cause:** The folder or ZIP file isn't an S-100 exchange set, its
  `CATALOG.XML` is missing, or the catalogue lists no datasets.
- **Fix:** Open the folder that has `CATALOG.XML` in it. If there isn't one, get
  the exchange set again.

### SND1010

**No renderable cells found in /charts/approaches.**

- **Cause:** The folder has no base cells (`.000` files), or the exchange set's
  catalogue lists cells that aren't there.
- **Fix:** Open the folder that has the cells. Update files such as `.001` need
  their base cell.

### SND1011

**This file isn't an RTZ or S-421 route.**

- **Cause:** The file is in another route format, or it's damaged.
- **Fix:** Export the route again from the system it came from, as RTZ or S-421.

### SND1012

**RTZ 2.0 isn't supported yet.**

- **Cause:** The route file is in a newer version of its format than SoundCharts
  and `s100` read.
- **Fix:** Export it in an older version, or update to the latest version.

### SND1013

**The route has fewer than two waypoints.**

- **Cause:** A route needs a start and an end.
- **Fix:** Add waypoints in the system it came from, and export it again.

## Permits and protected data

Commercial S-100 data is often encrypted. A chart supplier issues a permit that
opens it on one system, which has a system ID, also called a hardware ID.
[Protected exchange sets](../src/EncDotNet.S100.Viewer/README.md#protected-exchange-sets)
says how to set up both in SoundCharts, and
[Protected exchange sets](cli.md#protected-exchange-sets) in the CLI reference
covers `s100`.

### SND2101

**There's no system ID to open protected data with.**

- **Cause:** The data is encrypted, and no hardware ID is set up.
- **Fix in SoundCharts:** Add the system ID your permits are made for, in
  **Settings** > **Keys & certificates** > **Protected data**. It comes from the
  maker of your navigation system. SoundCharts can't create one.
- **Fix in `s100`:** Pass `--hardware-id-file`, or set the `S100_HARDWARE_ID`
  environment variable.

### SND2102

**There's no permit for this data.**

- **Cause:** None of your permits, and no permit inside the exchange set, lists
  the dataset.
- **Fix:** Get a permit for the dataset from your chart supplier. In
  SoundCharts, add it with **Add permit…**. With `s100`, pass it with
  `--permit`.

### SND2103

**The permit isn't signed, or doesn't match its signature.**

- **Cause:** `PERMIT.SIGN` is missing, one of the two files was changed or
  damaged, or they come from different permits.
- **Fix:** Keep `PERMIT.XML` and `PERMIT.SIGN` in the same folder, as your
  supplier sent them. If they're together, ask your supplier for both files
  again.

### SND2104

**The permit's issuer isn't trusted.**

- **Cause:** The certificate that signed the permit doesn't come from a scheme
  administrator you trust, or it isn't valid at this date.
- **Fix:** Check that the permit is from the supplier you expect, and that your
  computer's clock is right. If the supplier uses another scheme administrator
  than the IHO, get its certificate from the administrator itself and compare the
  fingerprint. Then add it in SoundCharts under **Settings** > **Keys &
  certificates** > **Scheme administrators**, or pass it to `s100` with
  `--trust-root`. If the certificate has expired, ask your supplier for a new
  permit.

> [!WARNING]
> Don't trust a certificate only because it came with the data. Trusting it
> tells SoundCharts to accept everything it signs.

### SND2105

**The permit expired before this data was issued.**

- **Cause:** The dataset is newer than the permit covers. A permit keeps opening
  the datasets issued up to its expiry date.
- **Fix:** Renew the permit with your chart supplier, then add the new one.

### SND2106

**The permit is for another edition of this data.**

- **Cause:** The permit names an edition or issue date, and the dataset has
  another one. It's also given when the exchange set doesn't say which edition a
  dataset is, or when an update's base dataset isn't in the exchange set.
- **Fix:** Use the exchange set and the permit that your supplier issued
  together, or ask for a permit for the edition you have.

### SND2107

**The permit was issued for another system.**

- **Cause:** The permit names the user permit of a system that isn't one of
  yours.
- **Fix:** Add the system that the permit was made for. If you replaced your
  system, ask your supplier for permits for the new one.

### SND2108

**The permit's key doesn't open this data. The system ID is probably wrong.**

- **Cause:** The permit covers the dataset, but the key in it doesn't decrypt it.
  Usually the hardware ID has a typing error, belongs to another system, or was
  recovered with the wrong manufacturer key. A damaged dataset can look the same.
- **Fix:** Check the hardware ID. In SoundCharts, remove the system and add it
  again. If other datasets open with the same permit, get the exchange set again.

### SND2109

**The protected file is damaged or incomplete.**

- **Cause:** The encrypted file isn't a whole number of blocks long, or can't be
  decompressed. The download or copy was probably cut short.
- **Fix:** Get the exchange set from your supplier again.

## Connections

These are about live sources such as AIS, position and sonar, online catalogues,
downloads, and sources on another computer. SoundCharts keeps trying to connect
to a live source that's switched on, so many of these go away by themselves.

### SND3001

**No computer named boat-pi.local was found. Check the address.**

- **Cause:** The name has a typing error, or this computer isn't connected to
  the network that knows it. Names that end in `.local` work only on the same
  network.
- **Fix:** Check the name and your network connection. For a device on board, try
  its IP address instead.

### SND3002

**Nothing answers at 192.168.4.20:10110. Check that it's running and the address is right.**

- **Cause:** The device or program isn't running, it uses another port, or a
  firewall blocks the connection.
- **Fix:** Start the device or program, and check the address and the port in its
  own settings.

### SND3003

**charts.example.com didn't answer in time.**

- **Cause:** The connection is slow or was lost, or the server is busy. A live
  service also gives this when it stops sending data.
- **Fix:** Check your network connection and try again later.

### SND3004

**Reached boat-pi.local, but its certificate isn't trusted by this computer.**

- **Cause:** The server made its own certificate, the certificate has expired, or
  it's for another name.
- **Fix:** Use a certificate from an authority this computer trusts, or add the
  server's own authority to this computer's trusted certificates. Check that this
  computer's clock is right.

> [!WARNING]
> On a server you don't know, this can mean that someone is intercepting the
> connection. Don't trust its certificate to make the error go away.

### SND3005

**boat-pi.local answered, but not with a secure connection. Check the port.**

- **Cause:** The address starts with `https`, and the port belongs to a service
  that doesn't use it.
- **Fix:** Use the port of the secure service, or set up a certificate on the
  server.

### SND3006

**The endpoint does not offer fleet.provider.v1.**

- **Cause:** The server answered, but it's another kind of source than the one
  you're adding, or an older version of it.
- **Fix:** Check that the address is for this kind of source, and update the
  server.

### SND3007

**The key was refused. Enter another one.**

- **Cause:** The key or token is wrong, was withdrawn, or has expired.
- **Fix:** Copy the key again from the service's website, without spaces, or ask
  for a new one.

### SND3008

**charts.example.com refused access.**

- **Cause:** The server needs an account, a key or a certificate, or it blocks
  your network. A shared feed's address has a secret in it that changes when the
  server makes a new one.
- **Fix:** Check that you can use the service, and enter what it asks for. For a
  shared feed, paste the new address the server printed.

### SND3009

**charts.example.com answered with an error: 503 ServiceUnavailable.**

- **Cause:** The server has a problem of its own, or you asked it too often. The
  number is the HTTP status that it sent.
- **Fix:** Try again later. If it keeps happening, tell the service's operator the
  number.

### SND3010

**The connection failed. Logs have the details.**

- **Cause:** The connection was lost, or it failed in a way that has no code of
  its own. The technical reason says how.
- **Fix:** Try again. If it keeps happening, open **Logs** in SoundCharts and look
  at the messages from the same time.

### SND3011

**The source reported a problem.**

- **Cause:** The connection works, and the source itself says that something is
  wrong, such as a sensor that's switched off. The technical reason is what it
  said.
- **Fix:** Look at the device or the add-in that the message comes from.

### SND3012

**There's no permission to use this source.**

- **Cause:** The operating system hasn't given SoundCharts permission, for
  example to use this computer's location.
- **Fix:** Allow it. On macOS, check **System Settings** > **Privacy & Security** >
  **Location Services**. On Windows, check **Settings** > **Privacy & security** >
  **Location**.

### SND3013

**This source isn't available.**

- **Cause:** This computer doesn't have it, it's switched off, or it isn't
  connected.
- **Fix:** Connect or switch on the device, or choose another source.

### SND3014

**This computer has no place to keep passwords and keys safe, so they can't be saved.**

- **Cause:** SoundCharts keeps keys in the macOS Keychain, in Windows, or in the
  Secret Service on Linux. Here there's none, or it isn't running.
- **Fix:** On Linux, install and unlock a keyring such as GNOME Keyring or
  KWallet. You can also give a key in an environment variable if the source's
  settings name one.

### SND3015

**The key couldn't be saved or read on this computer.**

- **Cause:** The place where this computer keeps keys is locked, or you chose not
  to let SoundCharts use it.
- **Fix:** Unlock it, allow SoundCharts when this computer asks, and try again.

### SND3016

**API key isn't set.**

- **Cause:** The source needs a setting that has no value.
- **Fix:** Edit the source and fill in the setting that the message names.

### SND3017

**The address is missing or isn't valid.**

- **Cause:** The source has no address, or the text isn't a web address.
- **Fix:** Edit the source and enter the whole address, such as
  `https://boat-pi.local:7443`.

### SND3018

**Use https for another computer. http works only with localhost.**

- **Cause:** An `http` connection isn't encrypted, so SoundCharts uses it only
  with programs on this computer.
- **Fix:** Use an address that starts with `https`. The server needs a certificate
  for that.

### SND3019

**charts.example.com has nothing at this address. Check the address.**

- **Cause:** The server works, but the file or service was moved or removed, or
  the address has a typing error.
- **Fix:** Check the address. Refresh the source in the Library to get the new
  addresses of its datasets.

## Add-ins

Add-ins are separate programs that give SoundCharts more sources.
[Add-ins](addins.md) says how they run and where they're installed.

### SND3101

**This add-in has not been reviewed yet. Review and allow it before SoundCharts can start it.**

- **Cause:** An add-in is a program that runs with your account, so it doesn't
  start until you allow it.
- **Fix:** Choose **Review…** and allow the add-in if you know where it comes from.

### SND3102

**Files in this add-in changed since it was last allowed. Review it again before SoundCharts can start it.**

- **Cause:** The add-in was updated, or something else changed its files.
- **Fix:** If you updated it, review and allow it again. If you didn't, get it
  again from its maker first.

### SND3103

**You chose not to run this add-in. Review it if you want to allow it.**

- **Cause:** You blocked the add-in when you reviewed it.
- **Fix:** Review it again to allow it, or remove the source that uses it.

### SND3104

**The add-in isn't in the add-ins folder.**

- **Cause:** Its folder was removed or renamed.
- **Fix:** Install the add-in again, or remove the source that uses it.

### SND3105

**The add-in didn't start.**

- **Cause:** The program in the add-in can't run on this computer, or it wasn't
  ready in time. The technical reason says more.
- **Fix:** Check that the add-in is made for this operating system and has
  everything it needs. **Logs** has what the add-in itself wrote.

### SND3106

**The add-in stopped unexpectedly.**

- **Cause:** The program ended by itself, which is usually a fault in it.
- **Fix:** Start it again. If it keeps stopping, send its maker what the add-in
  wrote in **Logs**.

### SND3107

**The add-in isn't what its addin.json file says.**

- **Cause:** The program that started gives another id or other sources than
  `addin.json` lists.
- **Fix:** Install the add-in again. If you're making it, give the same values in
  both places.

## Anything else

### SND9001

**Something unexpected went wrong.**

- **Cause:** An error that has no code of its own. It can be a fault in
  SoundCharts or `s100`. The technical reason after it is in English.
- **Fix:** Try again. If it keeps happening, search the
  [issues](https://github.com/philliphoff/EncDotNet.S100/issues) for the
  technical reason, or open one and include it. In SoundCharts, **Copy details**
  copies everything that's needed.

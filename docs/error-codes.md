# Error codes

SoundCharts and `s100` give some errors a code, such as `SND2102`. The code is
the same in every language and version, so you can search for it. This page
lists the codes with what each means, what causes it, and how to fix it.

In SoundCharts the code is under the message, with a **Help** link that opens
its entry here. `s100` and the log files put it before the message, which is
always in English:

```text
SND2106: Protected dataset '101ZZ00MIXNW.000' is edition 2, but its permit is for edition 1.
```

Errors without a code aren't listed yet. If this page doesn't help, search the
[issues](https://github.com/philliphoff/EncDotNet.S100/issues) for the code, or
open a new one.

| Codes | Area |
|---|---|
| `SND2101` to `SND2109` | [Permits and protected data](#permits-and-protected-data) |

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

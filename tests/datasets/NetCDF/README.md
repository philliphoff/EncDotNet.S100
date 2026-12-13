# NetCDF test fixtures

Synthetic NetCDF-4 files written by the NetCDF C library, for what the test
fixture writer (`tests/_shared/NetCdfFixtures.cs`, on PureHDF) can't write:
character (`NC_CHAR`) variables. netCDF-C stores `NC_CHAR` in HDF5 as a
dataset of one-byte fixed-length strings (`H5T_STRING`, size 1,
NUL-terminated, ASCII), the string length its last dimension; PureHDF's
writer has only one string length for a whole file, attributes included.
Every value was made up for the tests; nothing is copied from model output.

They were built with `tools/netcdf-fixtures/make_netcdf4_char_fixtures.py`
(netCDF4-python 1.7.5.1.post1 with netCDF-C 4.10.1 and HDF5 2.2.0). The
NetCDF tests (`NetCdf4CharTests`) read them from `TestData/NetCDF`.

| File | Bytes | Contents |
|---|---|---|
| `netcdf4-char.nc` | 10,601 | Char variables: `flag` (a scalar, `Y`), `name(name_strlen)` (`abc`, NUL-padded to 8), `place(place_strlen)` (`Göteborg` in UTF-8, nine bytes padded to 12), and `labels(label, label_len)`, four rows of 6: `alpha` (NUL-padded), an empty row (all NULs), `sixsix` (full, no NUL) and `pad  ` (two spaces, then a NUL). |
| `fvcom-netcdf4-times.nc` | 32,226 | An FVCOM-style mesh current file over three hourly steps from 2026-10-25 00:00 UTC: float32 `time` in modified Julian days, `Itime` in idealised units (`days since 0.0`, so unusable), `Itime2`, and `Times(time, DateStrLen)` chars such as `2026-10-25T00:00:00.000000`, chunked one time a chunk along the unlimited `time`; `lon`/`lat` on 5 nodes, `lonc`/`latc` and `u`/`v` on 3 elements. |

To rebuild them, see the script's header.

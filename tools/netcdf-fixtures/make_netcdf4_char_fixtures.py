"""Builds the synthetic NetCDF-4 character-variable fixtures in
tests/datasets/NetCDF with the NetCDF C library, so that they carry NC_CHAR
exactly as netCDF-C stores it in HDF5: a dataset of one-byte fixed-length
strings (H5T_STRING, size 1, NUL-terminated, ASCII), the string length its
last dimension. The test fixture writer (tests/_shared/NetCdfFixtures.cs,
on PureHDF) can't write that type.

Every value is made up here; no model output or other data is copied.

Needs Python 3.10+ and the netCDF4 wheel, which bundles netCDF-C and HDF5:

    python3 -m venv venv && venv/bin/pip install netCDF4 numpy
    venv/bin/python -I tools/netcdf-fixtures/make_netcdf4_char_fixtures.py OUT_DIR

What it writes (see tests/datasets/NetCDF/README.md):

- netcdf4-char.nc: char variables of every rank: a scalar, a 1-D string,
  a 1-D string in UTF-8 ("Göteborg", nine bytes), and a 2-D table whose rows are short (NUL-padded), empty (all NULs),
  exactly full (no NUL) and padded with spaces.
- fvcom-netcdf4-times.nc: an FVCOM-style mesh current file with float32
  modified Julian day time, Itime in idealised units ("days since 0.0", so
  unusable), Itime2, and char Times(time, DateStrLen) as FVCOM writes them.
"""

import sys
from pathlib import Path

import netCDF4
import numpy as np

MJD0 = np.datetime64("1858-11-17T00:00:00", "ms")
RUN = np.datetime64("2026-10-25T00:00:00", "ms")
HOURS = [0, 1, 2]


def chars(texts, length):
    """The texts as a (len(texts), length) array of single bytes, NUL-padded."""
    return netCDF4.stringtochar(np.array(texts, dtype=f"S{length}"))


def write_char_variables(path):
    with netCDF4.Dataset(path, "w", format="NETCDF4") as nc:
        nc.title = "NetCDF-4 char variables (synthetic test data)"
        nc.createDimension("name_strlen", 8)
        nc.createDimension("label", 4)
        nc.createDimension("label_len", 6)

        flag = nc.createVariable("flag", "S1", ())
        flag.long_name = "a scalar char"
        flag[...] = np.array(b"Y", dtype="S1")

        name = nc.createVariable("name", "S1", ("name_strlen",))
        name.long_name = "a 1-D char string"
        name[:] = chars(["abc"], 8)[0]

        # NC_CHAR holds bytes; text beyond ASCII is UTF-8, two bytes for "ö".
        nc.createDimension("place_strlen", 12)
        place = nc.createVariable("place", "S1", ("place_strlen",))
        place.long_name = "a 1-D char string in UTF-8"
        place[:] = np.frombuffer("Göteborg".encode("utf-8").ljust(12, b"\0"), dtype="S1")

        labels = nc.createVariable("labels", "S1", ("label", "label_len"))
        labels.long_name = "a 2-D char table"
        labels[:] = chars(["alpha", "", "sixsix", "pad  "], 6)


def write_fvcom_times(path):
    times = [RUN + np.timedelta64(h, "h") for h in HOURS]
    days = [(t - MJD0) / np.timedelta64(1, "D") for t in times]
    elements = [(50.05, -1.45), (50.10, -1.30), (50.20, -1.20)]
    nodes = len(elements) + 2

    with netCDF4.Dataset(path, "w", format="NETCDF4") as nc:
        nc.Conventions = "CF-1.0"
        nc.title = "FVCOM-style currents with char Times (synthetic test data)"
        nc.source = "FVCOM_4.4"
        nc.createDimension("time", None)
        nc.createDimension("node", nodes)
        nc.createDimension("nele", len(elements))
        nc.createDimension("DateStrLen", 26)

        # Small chunks along the unlimited time dimension keep the file small.
        # FVCOM src/mod_nctools.F FLOAT_TIME_OBJECT, ITIME_OBJECT,
        # ITIME2_OBJECT, DATETIME_OBJECT.
        time = nc.createVariable("time", "f4", ("time",), chunksizes=(len(HOURS),))
        time.long_name = "time"
        time.units = "days since 1858-11-17 00:00:00"
        time.format = "modified julian day (MJD)"
        time.time_zone = "UTC"
        time[:] = np.array(days, dtype="f4")

        itime = nc.createVariable("Itime", "i4", ("time",), chunksizes=(len(HOURS),))
        itime.units = "days since 0.0"
        itime.time_zone = "none"
        itime[:] = np.floor(days).astype("i4")

        itime2 = nc.createVariable("Itime2", "i4", ("time",), chunksizes=(len(HOURS),))
        itime2.units = "msec since 00:00:00"
        itime2.time_zone = "UTC"
        itime2[:] = [int(h * 3_600_000) for h in HOURS]

        strings = nc.createVariable("Times", "S1", ("time", "DateStrLen"))
        strings.time_zone = "UTC"
        strings[:] = chars([str(t) + "000" for t in times], 26)

        for name, values, units, standard, long in [
            ("lon", [-1.5 + 0.08 * n for n in range(nodes)], "degrees_east", "longitude", "nodal longitude"),
            ("lat", [50.0 + 0.07 * n for n in range(nodes)], "degrees_north", "latitude", "nodal latitude"),
        ]:
            v = nc.createVariable(name, "f4", ("node",))
            v.units, v.standard_name, v.long_name = units, standard, long
            v[:] = values
        for name, values, units, standard, long in [
            ("lonc", [e[1] for e in elements], "degrees_east", "longitude", "zonal longitude"),
            ("latc", [e[0] for e in elements], "degrees_north", "latitude", "zonal latitude"),
        ]:
            v = nc.createVariable(name, "f4", ("nele",))
            v.units, v.standard_name, v.long_name = units, standard, long
            v[:] = values

        for name, standard, east in [("u", "eastward_sea_water_velocity", True), ("v", "northward_sea_water_velocity", False)]:
            v = nc.createVariable(name, "f4", ("time", "nele"), fill_value=np.float32(-999))
            v.units = "meters s-1"
            v.standard_name = standard
            v[:] = [[0.1 * (e + 1) + 0.05 * t if east else 0.3 for e in range(len(elements))] for t in range(len(HOURS))]


def main():
    if len(sys.argv) != 2:
        sys.exit(f"usage: {sys.argv[0]} OUT_DIR")
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    write_char_variables(out / "netcdf4-char.nc")
    write_fvcom_times(out / "fvcom-netcdf4-times.nc")
    print(f"netCDF-C {netCDF4.__netcdf4libversion__}, HDF5 {netCDF4.__hdf5libversion__}, netCDF4-python {netCDF4.__version__}")
    for f in sorted(out.glob("*.nc")):
        print(f"{f.name}: {f.stat().st_size} bytes")


if __name__ == "__main__":
    main()

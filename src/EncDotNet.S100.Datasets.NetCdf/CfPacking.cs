namespace EncDotNet.S100.Datasets.NetCdf;

/// <summary>A variable's missing-value rules and unpacking.</summary>
internal sealed class CfPacking
{
    private readonly double[] _missing;
    private readonly double _validMin;
    private readonly double _validMax;
    private readonly double _scale;
    private readonly double _offset;

    private CfPacking(double[] missing, double validMin, double validMax, double scale, double offset)
    {
        _missing = missing;
        _validMin = validMin;
        _validMax = validMax;
        _scale = scale;
        _offset = offset;
    }

    public static CfPacking For(NetCdfVariable variable, CfUnitConversion unit)
    {
        var missing = new List<double>();
        if (variable.FindAttribute("_FillValue") is { Numbers.Count: > 0 } fill)
            missing.AddRange(fill.Numbers);
        else if (DefaultFill(variable.DataType) is { } defaultFill)
            missing.Add(defaultFill);
        if (variable.FindAttribute("missing_value") is { Numbers.Count: > 0 } missingValue)
            missing.AddRange(missingValue.Numbers);

        double validMin = double.NegativeInfinity, validMax = double.PositiveInfinity;
        if (variable.FindAttribute("valid_range") is { Numbers.Count: >= 2 } range)
        {
            validMin = range.Numbers[0];
            validMax = range.Numbers[1];
        }

        if (variable.FindAttribute("valid_min")?.FirstNumber is { } min)
            validMin = min;
        if (variable.FindAttribute("valid_max")?.FirstNumber is { } max)
            validMax = max;

        double scale = variable.FindAttribute("scale_factor")?.FirstNumber ?? 1;
        double offset = variable.FindAttribute("add_offset")?.FirstNumber ?? 0;
        // stored = (raw × scale + offset) × factor + unit offset
        return new CfPacking(missing.ToArray(), validMin, validMax, scale * unit.Factor, offset * unit.Factor + unit.Offset);
    }

    public float Unpack(double raw)
    {
        if (double.IsNaN(raw) || raw < _validMin || raw > _validMax)
            return float.NaN;
        foreach (var missing in _missing)
        {
            // A float32 fill stored as float and read as double compares exactly;
            // compare as float too for fills written in double attributes.
            if (raw == missing || (float)raw == (float)missing)
                return float.NaN;
        }

        return (float)(raw * _scale + _offset);
    }

    // The NetCDF default fill values (netcdf.h NC_FILL_*). Bytes have no
    // default fill for missing-value purposes (NetCDF User Guide).
    private static double? DefaultFill(NetCdfDataType type) => type switch
    {
        NetCdfDataType.Short => -32767,
        NetCdfDataType.Int => -2147483647,
        NetCdfDataType.Float => 9.9692099683868690e+36f,
        NetCdfDataType.Double => 9.9692099683868690e+36,
        NetCdfDataType.UShort => 65535,
        NetCdfDataType.UInt => 4294967295,
        _ => null,
    };
}

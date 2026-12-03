namespace EncDotNet.S100.Pipelines.Coverage;

/// <summary>
/// Thrown when a gridded input can't be read as the regular
/// latitude/longitude grid a reader or converter needs: for example a
/// curvilinear or projected grid, an unstructured mesh, unevenly spaced
/// coordinates, or a regional grid that crosses the antimeridian. The
/// message says why, in words a user can act on.
/// </summary>
/// <remarks>
/// It isn't tied to one kind of data: the NetCDF water level reader throws it
/// as it is, and the weather grid model throws the derived
/// <c>UnsupportedWeatherGridException</c>. Catch this type to handle both.
/// </remarks>
public class UnsupportedGridException : NotSupportedException
{
    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">Why the grid isn't supported.</param>
    public UnsupportedGridException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    /// <param name="message">Why the grid isn't supported.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public UnsupportedGridException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

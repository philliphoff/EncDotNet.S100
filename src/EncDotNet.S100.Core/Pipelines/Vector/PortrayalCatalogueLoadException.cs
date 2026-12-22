namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Thrown when a vector portrayal catalogue can't be used to portray: its rule
/// files mix Lua and XSLT (S-100 Part 9a §9a-10, §9a-13), declare a
/// <c>fileFormat</c> that is no rule language (Part 9 §9-13.3.31), or leave no
/// single entry rule to run (Part 9 §9-13.3.29).
/// </summary>
/// <remarks>
/// This is a packaging defect of the catalogue, not of the dataset: no rule of
/// the catalogue can run, so the render fails with a message that names the
/// offending files or the candidate entry rules (see the missing-value policy
/// in <c>docs/design/api-conventions.md</c>).
/// </remarks>
public sealed class PortrayalCatalogueLoadException : Exception
{
    /// <summary>Initializes the exception with a message naming the defect.</summary>
    /// <param name="message">What is wrong with the catalogue, naming the files involved.</param>
    public PortrayalCatalogueLoadException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes the exception with a message and the underlying cause.</summary>
    /// <param name="message">What is wrong with the catalogue, naming the files involved.</param>
    /// <param name="innerException">The underlying cause.</param>
    public PortrayalCatalogueLoadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

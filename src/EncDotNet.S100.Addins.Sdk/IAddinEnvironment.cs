namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Where an add-in runs. Registered in the add-in's services by
/// <see cref="AddinApplication.CreateBuilder(string[])"/>.
/// </summary>
public interface IAddinEnvironment
{
    /// <summary>The add-in identifier.</summary>
    string AddinId { get; }

    /// <summary>How the add-in listens.</summary>
    AddinTransport Transport { get; }

    /// <summary>
    /// A folder the add-in may write to, which exists. When the host started the
    /// add-in, it's the host's <c>S100_ADDIN_DATA_DIR</c> for this add-in;
    /// otherwise a folder for the add-in under the user's temporary folder.
    /// </summary>
    /// <remarks>
    /// Don't write to the add-in's own folder: the host fingerprints every file
    /// in it, so a change there makes the user review the add-in again.
    /// </remarks>
    string DataDirectory { get; }
}

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// How own ship uses an AIS vessel (own-ship UX design P7, decision Q1).
/// </summary>
internal enum HelmVesselMode
{
    /// <summary>
    /// <b>Start from this vessel</b>: own ship copies the vessel's position,
    /// course, speed and size once, then sails on its own. Later reports
    /// from the vessel don't move it.
    /// </summary>
    StartFrom,

    /// <summary>
    /// <b>Shadow this vessel</b>: own ship sits on the vessel and takes each
    /// of its reports until released. When the vessel stops reporting, own
    /// ship dead-reckons from the last report (lost), and picks it up again
    /// when reports resume.
    /// </summary>
    Shadow,
}

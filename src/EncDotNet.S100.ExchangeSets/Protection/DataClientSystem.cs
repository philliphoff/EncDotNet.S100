namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// An end-user system that permits are issued for: its hardware id and, when
/// known, the user permit that was given to Data Servers.
/// </summary>
/// <remarks>
/// S-100 Edition 5.2.1 Part 15 §15-7.3. A permit file names its system by user
/// permit (§15-7.4.2), which can't be related to a hardware id without the
/// manufacturer key. Giving the user permit lets <see cref="PermitStore"/> pick
/// the permits meant for this system; without it they are all tried.
/// </remarks>
public sealed class DataClientSystem
{
    /// <summary>Creates a system from its hardware id.</summary>
    /// <param name="hardwareId">The system's hardware id (<c>HW_ID</c>).</param>
    /// <param name="userPermit">The system's user permit, if known.</param>
    public DataClientSystem(HardwareId hardwareId, UserPermit? userPermit = null)
    {
        ArgumentNullException.ThrowIfNull(hardwareId);
        HardwareId = hardwareId;
        UserPermit = userPermit;
    }

    /// <summary>The system's hardware id (<c>HW_ID</c>), which unwraps the cell keys of its permits.</summary>
    public HardwareId HardwareId { get; }

    /// <summary>The system's user permit, or <see langword="null"/> when unknown.</summary>
    public UserPermit? UserPermit { get; }

    /// <summary>
    /// Creates a system by recovering the hardware id from its user permit
    /// (§15-7.3.1.1).
    /// </summary>
    /// <param name="userPermit">The system's user permit.</param>
    /// <param name="manufacturerKey">The 16-byte manufacturer key (<c>M_KEY</c>).</param>
    /// <returns>The system.</returns>
    public static DataClientSystem FromUserPermit(UserPermit userPermit, ReadOnlySpan<byte> manufacturerKey)
    {
        ArgumentNullException.ThrowIfNull(userPermit);
        return new DataClientSystem(userPermit.DecryptHardwareId(manufacturerKey), userPermit);
    }
}

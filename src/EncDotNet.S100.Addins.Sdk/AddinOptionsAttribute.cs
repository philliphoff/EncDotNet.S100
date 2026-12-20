namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Marks a <c>partial record</c> as an add-in's options. The SDK's source
/// generator implements <see cref="IAddinOptions{TSelf}"/> on it: the option
/// descriptors and default values the add-in reports in <c>GetManifest</c>,
/// and a binder from the host's configuration map.
/// </summary>
/// <remarks>
/// Each public property marked with <see cref="AddinOptionAttribute"/> is an
/// option. Its type sets its kind: <see cref="string"/> is text (or a secret),
/// <see cref="bool"/> boolean, <see cref="int"/> and <see cref="long"/>
/// integer, <see cref="double"/> number, <see cref="TimeSpan"/> duration,
/// <see cref="Uri"/> URL, and an enum a choice of its member names. A
/// <c>required</c> property is a required option. A property's initializer is
/// its default value.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AddinOptionsAttribute : Attribute;

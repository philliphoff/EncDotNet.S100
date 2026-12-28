namespace EncDotNet.S100.Viewer.Resources;

// Input sets that are used beside or in place of the user's AIS, position and sonar inputs (#2237).
internal static partial class Strings
{
    public static string InputSet_ReplacesFormat => Get(nameof(InputSet_ReplacesFormat));
    public static string InputSet_AddsFormat => Get(nameof(InputSet_AddsFormat));
    public static string InputSet_SonarAsideFormat => Get(nameof(InputSet_SonarAsideFormat));
    public static string InputSet_SummaryFormat => Get(nameof(InputSet_SummaryFormat));
    public static string InputSet_State_Held => Get(nameof(InputSet_State_Held));
}

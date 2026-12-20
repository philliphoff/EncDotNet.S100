; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
S100ADDIN001 | EncDotNet.S100.Addins.Sdk | Error | Add-in options must be a top-level partial record
S100ADDIN002 | EncDotNet.S100.Addins.Sdk | Error | Unsupported add-in option type
S100ADDIN003 | EncDotNet.S100.Addins.Sdk | Error | Invalid secret option
S100ADDIN004 | EncDotNet.S100.Addins.Sdk | Error | Add-in option isn't settable
S100ADDIN005 | EncDotNet.S100.Addins.Sdk | Error | Unsupported [Range] on an add-in option
S100ADDIN006 | EncDotNet.S100.Addins.Sdk | Error | Duplicate add-in option name
S100ADDIN007 | EncDotNet.S100.Addins.Sdk | Warning | Add-in options type has no options

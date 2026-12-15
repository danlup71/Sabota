module Sabota.CompilerDiagnosticsTypes

type CompilerDiagnostic =
    { FilePath: string
      StartLine: int
      StartColumn: int
      EndLine: int option
      EndColumn: int option
      Severity: string
      Code: string
      Message: string
      RawText: string }
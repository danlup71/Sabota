module Sabota.Types.CompilerDiagnosticsTypes

open Sabota.Types.AliasTypes

type CompilerDiagnostic =
    { FilePath: FileSystemPath
      StartLine: int
      StartColumn: int
      EndLine: int option
      EndColumn: int option
      Severity: string
      Code: string
      Message: string
      RawText: string }
    
type CompilerDiagnosticAttribution =
    | AttributedToCandidate of ActivationId
    | UnmappedDiagnostic
    | AmbiguousDiagnostic of string    
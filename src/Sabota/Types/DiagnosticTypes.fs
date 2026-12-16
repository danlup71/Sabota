module Sabota.DiagnosticTypes

open Sabota.MutatorTypes
open Sabota.Types.AliasTypes

type RewrittenMutationSourceMap =
    { File: FileSystemPath
      RewrittenSource: RewrittenSourceWithLocations }

type CompilerDiagnosticAttribution =
    | AttributedToCandidate of ActivationId
    | UnmappedDiagnostic
    | AmbiguousDiagnostic of string
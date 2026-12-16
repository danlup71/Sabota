module Sabota.DiagnosticTypes

open Sabota.MutatorTypes

type RewrittenMutationSourceMap =
    { File: string
      RewrittenSource: RewrittenSourceWithLocations }

type CompilerDiagnosticAttribution =
    | AttributedToCandidate of int
    | UnmappedDiagnostic
    | AmbiguousDiagnostic of string
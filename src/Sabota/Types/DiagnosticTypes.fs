module Sabota.DiagnosticTypes

open Sabota.MutatorTypes

type GeneratedMutationSourceMap =
    { File: string
      InstrumentedFile: InstrumentedMutationFile }

type CompilerDiagnosticAttribution =
    | AttributedToCandidate of int
    | UnmappedDiagnostic
    | AmbiguousDiagnostic of string
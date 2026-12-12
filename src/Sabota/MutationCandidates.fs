module Sabota.MutationCandidates

open Sabota.MutationTypes

type MutationId = int

type MutationCandidate =
    {
        Id : MutationId
        Kind : MutationKind
        File: string
        Range : FSharp.Compiler.Text.Range
        InstrumentationRange : FSharp.Compiler.Text.Range option
        Original : string
        Replacement : string
        SurvivorInterpretation : string
    }
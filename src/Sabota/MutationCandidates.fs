module Sabota.MutationCandidates

open Sabota.MutationTypes

type MutationId = int

type CustomMatchClauseContext =
    { PatternRange: FSharp.Compiler.Text.Range
      ResultRange: FSharp.Compiler.Text.Range
      CasePatternRange: FSharp.Compiler.Text.Range
      GuardRange: FSharp.Compiler.Text.Range option
      IsNullaryCase: bool
      PayloadPatternCount: int }

type MutationCandidate =
    {
        Id : MutationId
        Kind : MutationKind
        File: string
        Range : FSharp.Compiler.Text.Range
        InstrumentationRange : FSharp.Compiler.Text.Range option
        CustomMatchClauseContext: CustomMatchClauseContext option
        CustomUnionTypeName: string option
        Original : string
        Replacement : string
        SurvivorInterpretation : string
    }
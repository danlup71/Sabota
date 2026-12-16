module Sabota.MutationCandidates

open Sabota.MutationTypes
open Sabota.Types.AliasTypes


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
        File: FileSystemPath
        Range : FSharp.Compiler.Text.Range
        MutationSiteRange : FSharp.Compiler.Text.Range option
        CustomMatchClauseContext: CustomMatchClauseContext option
        CustomUnionTypeName: string option
        Original : string
        Replacement : string
        SurvivorInterpretation : string
    }
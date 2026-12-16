module Sabota.VisitorTypes

open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open Sabota.MutationCandidates
open Sabota.MutationTypes



type internal SourceRangeKey =
    { StartLine: int
      StartColumn: int
      EndLine: int
      EndColumn: int }

type internal CandidateForExpressionResult =
    { CandidateRange: range option
      ProcessedFunctionRanges: Set<SourceRangeKey> }

type internal CandidateDiscoveryContext =
    { DiscoveredUnionCases: DiscoveredUnionCase list
      AllowedCustomMutations: Map<string, MutationDefinition>
      AllowedBuiltInCategories: MutationCategory list
      SemanticCheckResults: FSharpCheckFileResults option
      SourceLines: string array
      File: string
      UnionCaseDeclarationRanges: range list
      mutable NextId: MutationId
      mutable Candidates: MutationCandidate list
      mutable ProcessedFunctionRanges: Set<SourceRangeKey> }
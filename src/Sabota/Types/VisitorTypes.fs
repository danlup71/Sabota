module Sabota.VisitorTypes

open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.Types.AliasTypes

type FileMutationSummary =
    {
        File: FileSystemPath
        MutationCount: int
    }

type CategoryMutationSummary =
    {
        Category: MutationCategory
        Count: int
    }

type DiscoverySummary =
    {
        TotalFiles: int
        TotalMutations: int
        Files: FileMutationSummary list
        Categories: CategoryMutationSummary list
    }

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
      File: FileSystemPath
      UnionCaseDeclarationRanges: range list
      mutable NextId: MutationId
      mutable Candidates: MutationCandidate list
      mutable ProcessedFunctionRanges: Set<SourceRangeKey> }
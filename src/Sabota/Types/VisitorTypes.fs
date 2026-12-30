module Sabota.Types.VisitorTypes

open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open Sabota.Types.MutationCandidates
open Sabota.Types.MutationTypes
open Sabota.Types.AliasTypes

type FileMutationSummary =
    {
        File: FileSystemPath
        MutationCount: Count
    }

type CategoryMutationSummary =
    {
        Category: MutationCategory
        Count: Count
    }

type DiscoverySummary =
    {
        TotalFiles: Count
        TotalMutations: Count
        Files: FileMutationSummary list
        Categories: CategoryMutationSummary list
    }

type SourceRangeKey =
    { StartLine: int
      StartColumn: int
      EndLine: int
      EndColumn: int }

type CandidateForExpressionResult =
    { CandidateRange: range option
      ProcessedFunctionRanges: Set<SourceRangeKey> }

type CandidateDiscoveryContext =
    { DiscoveredUnionCases: DiscoveredUnionCase list
      AllowedCustomMutations: Map<string, MutationDefinition>
      AllowedBuiltInCategories: MutationCategory list
      SemanticCheckResults: FSharpCheckFileResults option
      SourceLines: string array
      File: FileSystemPath
      UnionCaseDeclarationRanges: range list
      mutable NextId: MutationId
      mutable Candidates: Mutation list
      mutable ProcessedFunctionRanges: Set<SourceRangeKey> }
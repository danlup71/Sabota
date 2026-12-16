module Sabota.MutatorTypes

open Sabota.MutationCandidates
open Sabota.Types.AliasTypes

type SourceFileWithDiscoveredCandidates =
    { File: FileSystemPath
      Source: SourceCode
      Candidates: MutationCandidate list }

type MutationCandidateWithActivationId =
    { ActivationId: ActivationId
      Candidate: MutationCandidate }

type MutatedExpressionWithActivationId =
    { ActivationId: ActivationId
      MutatedExpression: CodeFragment }

type SourceFileWithMutationCandidates =
    { File: FileSystemPath
      Source: SourceCode
      Candidates: MutationCandidateWithActivationId list }

/// In this tuple the offset refers to the beginning of the source file
type RewrittenCandidateLocation =
    { ActivationId: ActivationId
      StartOffset: int
      EndOffset: int }

/// In this tuple the offset refers to the beginning of the ReplacementText range 
type RewrittenCandidateLocationReferenced =
    { ActivationId: ActivationId
      StartOffset: int
      EndOffset: int }

type RewrittenSourceWithLocations =
    { Source: SourceCode
      CandidateLocations: RewrittenCandidateLocation list }

type MutationRewrite =
    { StartOffset: int
      EndOffset: int
      CandidateIds: MutationId list
      CandidateExpressions: MutatedExpressionWithActivationId list
      CandidateLocationRanges: RewrittenCandidateLocationReferenced list
      ReplacementText: string }

type LocatedMutationCandidate =
    { MutationCandidateWithActivationId: MutationCandidateWithActivationId
      MutationSiteRange: FSharp.Compiler.Text.Range
      StartOffset: int
      EndOffset: int }

type LocatedMutationGroup =
    { StartOffset: int
      EndOffset: int
      Candidates: LocatedMutationCandidate list }
module Sabota.Types.MutatorTypes

open Sabota.Types.MutationCandidates
open Sabota.Types.AliasTypes

type SourceFileWithDiscoveredCandidates =
    { File: FileSystemPath
      Source: SourceCode
      Candidates: Mutation list }

type MutationWithActivationId =
    { ActivationId: ActivationId
      Candidate: Mutation }

type SourceFileWithMutationCandidates =
    { File: FileSystemPath
      Source: SourceCode
      Candidates: MutationWithActivationId list }

/// In this tuple the offset refers to the beginning of the ReplacementText range 
type RewrittenCandidateLocationReferenced =
    { ActivationId: ActivationId
      StartOffset: int
      EndOffset: int }



type MutatedExpressionWithActivationId =
    { ActivationId: ActivationId
      MutatedExpression: CodeFragment }

type MutationRewrite =
    { StartOffset: int
      EndOffset: int
      CandidateIds: MutationId list
      CandidateExpressions: MutatedExpressionWithActivationId list
      CandidateLocationRanges: RewrittenCandidateLocationReferenced list
      ReplacementText: CodeFragment }

// the rewrite ranges identify regions in the **original source**. To attribute custom build errors, Sabota 
// separately tracks `RewrittenCandidateLocation` ranges in the **rewritten source**

type MutationWithRewriteRange =
    { CandidateWithActivationId: MutationWithActivationId
      MutationSiteRange: FSharp.Compiler.Text.Range
      StartOffset: int
      EndOffset: int }

/// TODO danlup: for a custom match clause, the offsets can cover the entire clause, while `MutationSiteRange` covers its pattern.
/// Also, the current nested-site path creates groups with **one mutation each**. The second name describes the type’s
/// shape, but we might reconsider whether that group type is needed at all
type MutationWithRewriteRangeGroup =
    { StartOffset: int
      EndOffset: int
      Candidates: MutationWithRewriteRange list }
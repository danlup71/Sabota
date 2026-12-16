module Sabota.MutatorTypes

open Sabota.MutationCandidates

type MutationFileDiscovery =
    { File: string
      Source: string
      Candidates: MutationCandidate list }

type IndexedMutationCandidate =
    { RuntimeIndex: int
      Candidate: MutationCandidate }

type SourceFileWithMutationCandidates =
    { File: string
      Source: string
      Candidates: IndexedMutationCandidate list }

type RewrittenCandidateLocation =
    { RuntimeIndex: int
      StartOffset: int
      EndOffset: int }

type RewrittenSourceWithLocations =
    { Source: string
      CandidateLocations: RewrittenCandidateLocation list }

type internal MutationRewrite =
    { StartOffset: int
      EndOffset: int
      CandidateIds: MutationId list
      CandidateBranches: (int * string) list
      CandidateLocationRanges: (int * int * int) list
      ReplacementText: string }

type internal LocatedMutationCandidate =
    { IndexedMutationCandidate: IndexedMutationCandidate
      MutationSiteRange: FSharp.Compiler.Text.Range
      StartOffset: int
      EndOffset: int }

type internal LocatedMutationGroup =
    { StartOffset: int
      EndOffset: int
      Candidates: LocatedMutationCandidate list }
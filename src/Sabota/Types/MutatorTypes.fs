module Sabota.MutatorTypes

open Sabota.MutationCandidates

type MutationFileDiscovery =
    { File: string
      Source: string
      Candidates: MutationCandidate list }

type IndexedMutationCandidate =
    { RuntimeIndex: int
      Candidate: MutationCandidate }

type MutationBatchFile =
    { File: string
      Source: string
      Candidates: IndexedMutationCandidate list }

type MutationGeneratedLocation =
    { RuntimeIndex: int
      StartOffset: int
      EndOffset: int }

type InstrumentedMutationFile =
    { Source: string
      CandidateLocations: MutationGeneratedLocation list }

type internal MutationSourceEdit =
    { StartOffset: int
      EndOffset: int
      CandidateIds: int list
      CandidateBranches: (int * string) list
      CandidateLocationRanges: (int * int * int) list
      ReplacementText: string }

type internal LocatedMutationCandidate =
    { IndexedCandidate: IndexedMutationCandidate
      InstrumentationRange: FSharp.Compiler.Text.Range
      StartOffset: int
      EndOffset: int }

type internal LocatedMutationGroup =
    { StartOffset: int
      EndOffset: int
      Candidates: LocatedMutationCandidate list }
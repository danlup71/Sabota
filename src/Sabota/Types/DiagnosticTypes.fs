module Sabota.DiagnosticTypes

open Sabota.Types.AliasTypes

/// In this tuple the offset refers to the beginning of the source file
type RewrittenCandidateLocation =
    { ActivationId: ActivationId
      StartOffset: int
      EndOffset: int }

type RewrittenSourceWithLocations =
    { Source: SourceCode
      CandidateLocations: RewrittenCandidateLocation list }

type RewrittenMutationSourceMap =
    { File: FileSystemPath
      RewrittenSource: RewrittenSourceWithLocations }


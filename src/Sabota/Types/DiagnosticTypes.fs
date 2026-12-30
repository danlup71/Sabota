module Sabota.Types.DiagnosticTypes

open Sabota.Types.AliasTypes

/// In this tuple the offset refers to the beginning of the source file
type RewrittenCandidateLocation =
    { ActivationId: ActivationId
      StartOffset: int
      EndOffset: int }
    member this.GetGeneratedExpression(source: SourceCode) =
        source.Substring(this.StartOffset, this.EndOffset - this.StartOffset)

type RewrittenSourceWithLocations =
    { Source: SourceCode
      CandidateLocations: RewrittenCandidateLocation list }

type RewrittenMutationSourceMap =
    { File: FileSystemPath
      RewrittenSource: RewrittenSourceWithLocations }


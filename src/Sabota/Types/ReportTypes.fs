module Sabota.Types.ReportTypes

open Sabota.Types.WorkspaceTypes

type ReportMutationResult =
    { Mutation: MutationResult
      PreviewOriginal: string
      PreviewMutated: string }
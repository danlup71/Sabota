module Sabota.WorkspaceTypes

open System
open Sabota.MutatorTypes
open Sabota.MutationTypes

type MutationCategoryDiscovery =
    { Category: MutationCategory
      Files: MutationFileDiscovery list }

type CategoryWorktree =
    { Folder: string
      SolutionDir: string
      TestProject: string }

type CustomMutationBuildState =
    { ActiveBatchFiles: MutationBatchFile list
      FailedRuntimeIndexes: int list
      FailedResults: MutationResult list
      RequiresFinalBuild: bool }

type internal CustomMutationBuildFailure =
    { RuntimeIndex: int
      DiagnosticText: string }

type internal CustomFailureTriage =
    { ExcludedRuntimeIndexes: int list
      Failures: CustomMutationBuildFailure list }

type internal CustomRecoveryProgress =
    { ActiveRuntimeIndexes: int list
      FailedRuntimeIndexes: int list
      FailedResults: MutationResult list }

type internal MutationAnalysisProgress =
    { TotalTests: int
      mutable TestsCompleted: int
      mutable TotalTestTime: TimeSpan }
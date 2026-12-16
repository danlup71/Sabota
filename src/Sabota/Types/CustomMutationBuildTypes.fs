module Sabota.CustomMutationBuildTypes

open Sabota.FilesTypes
open Sabota.WorkspaceTypes
open Sabota.MutatorTypes
open Sabota.PerformanceTypes

type CustomMutationBuildState =
    { ActiveBatchFiles: SourceFileWithMutationCandidates list
      FailedRuntimeIndexes: int list
      FailedResults: MutationResult list
      RequiresFinalBuild: bool }
    
    static member Empty() =
        { ActiveBatchFiles = []
          FailedRuntimeIndexes = []
          FailedResults = []
          RequiresFinalBuild = false }

type CustomMutationBuildFailure =
    { RuntimeIndex: int
      DiagnosticText: string }

type CustomFailureTriage =
    { ExcludedRuntimeIndexes: int list
      Failures: CustomMutationBuildFailure list }

type CustomRecoveryProgress =
    { ActiveRuntimeIndexes: int list
      FailedRuntimeIndexes: int list
      FailedResults: MutationResult list }

type CustomMutationBuildContext =
    { BuildBatch: string -> string -> int -> TimingCollector -> RunnerBatchResult
      SolutionRoot: string
      WorkFolder: string
      SolutionDir: string
      TestProject: string
      TimeoutSeconds: int
      BatchFiles: SourceFileWithMutationCandidates list
      IndexedCustomCandidates: IndexedMutationCandidate list
      AllRuntimeIndexes: int list
      Collector: TimingCollector }
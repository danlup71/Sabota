module Sabota.CustomMutationBuildTypes

open Sabota.FilesTypes
open Sabota.WorkspaceTypes
open Sabota.MutatorTypes
open Sabota.PerformanceTypes
open Sabota.Types.AliasTypes

type CustomMutationBuildState =
    { ActiveBatchFiles: SourceFileWithMutationCandidates list
      FailedRuntimeIndexes: ActivationId list
      FailedResults: MutationResult list
      RequiresFinalBuild: bool }
    
    static member Empty() =
        { ActiveBatchFiles = []
          FailedRuntimeIndexes = []
          FailedResults = []
          RequiresFinalBuild = false }

type CustomMutationBuildFailure =
    { RuntimeIndex: ActivationId
      DiagnosticText: string }

type CustomFailureTriage =
    { ExcludedRuntimeIndexes: ActivationId list
      Failures: CustomMutationBuildFailure list }

type CustomRecoveryProgress =
    { ActiveRuntimeIndexes: ActivationId list
      FailedRuntimeIndexes: ActivationId list
      FailedResults: MutationResult list }

type CustomMutationBuildContext =
    { BuildBatch: FileSystemPath -> FileSystemPath -> int -> TimingCollector -> RunnerBatchResult
      SolutionRoot: FileSystemPath
      WorkFolder: FileSystemPath
      SolutionDir: FileSystemPath
      TestProject: FileSystemPath
      TimeoutSeconds: int
      BatchFiles: SourceFileWithMutationCandidates list
      IndexedCustomCandidates: MutationCandidateWithActivationId list
      AllRuntimeIndexes: ActivationId list
      Collector: TimingCollector }
module Sabota.Types.CustomMutationBuildTypes

open Sabota.Types.FilesTypes
open Sabota.Types.WorkspaceTypes
open Sabota.Types.MutatorTypes
open Sabota.Types.PerformanceTypes
open Sabota.Types.AliasTypes

type CustomMutationBuildState =
    { ActiveBatchFiles: SourceFileWithMutationCandidates list
      FailedRuntimeIndexes: ActivationId list
      FailedResults: MutationResult list }
    
    static member Empty() =
        { ActiveBatchFiles = []
          FailedRuntimeIndexes = []
          FailedResults = [] }

type CustomMutationBuildFailure =
    { RuntimeIndex: ActivationId
      DiagnosticText: string }

type ResolvedCustomMutationBuildFailures =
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
      IndexedCustomCandidates: MutationWithActivationId list
      AllRuntimeIndexes: ActivationId list
      Collector: TimingCollector }
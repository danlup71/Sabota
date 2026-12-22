module Sabota.WorkspaceOrchestrator

open System
open Sabota.MultiError
open Sabota.MutationTypes
open Sabota.Progress
open Sabota.Types.IO
open Sabota.Workspace
open Sabota.WorkspaceTypes

type WorkspaceExecutionMode =
    | Serial
    | Parallel

let executionModeForConfig (config: ConfigDefaults) =
    if config.Parallelization then
        WorkspaceExecutionMode.Parallel
    else
        WorkspaceExecutionMode.Serial

let runSerialWithIO (io: IO) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Sabota.Workspace.runMutationAnalysisWithIO io progressRegistry workspaceId stopProgressRenderer workspace

let runParallelWithIO (io: IO) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Sabota.WorkspaceParallel.runMutationAnalysisWithIO io progressRegistry stopProgressRenderer workspace

let runWithIO (io: IO) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    match executionModeForConfig workspace.Config with
    | WorkspaceExecutionMode.Serial ->
        let workspaceId = WorkspaceId(Guid.NewGuid())
        runSerialWithIO io progressRegistry workspaceId stopProgressRenderer workspace
    | WorkspaceExecutionMode.Parallel ->
        runParallelWithIO io progressRegistry stopProgressRenderer workspace
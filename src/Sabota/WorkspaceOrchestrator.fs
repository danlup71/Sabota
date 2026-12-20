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

let executionModeForTimeout timeoutSeconds =
    if timeoutSeconds < defaultTestTimeoutSeconds then
        WorkspaceExecutionMode.Serial
    else
        WorkspaceExecutionMode.Parallel

let runSerialWithIO (io: IO) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Sabota.Workspace.runMutationAnalysisWithIO io progressRegistry workspaceId stopProgressRenderer workspace

let runParallelWithIO (io: IO) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Sabota.WorkspaceParallel.runMutationAnalysisWithIO io progressRegistry stopProgressRenderer workspace

let runWithIO (io: IO) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    match executionModeForTimeout workspace.Config.TimeoutSeconds with
    | WorkspaceExecutionMode.Serial ->
        let workspaceId = WorkspaceId(Guid.NewGuid())
        runSerialWithIO io progressRegistry workspaceId stopProgressRenderer workspace
    | WorkspaceExecutionMode.Parallel ->
        runParallelWithIO io progressRegistry stopProgressRenderer workspace
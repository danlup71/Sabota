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

let runSerial (io: IO) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Sabota.Workspace.runMutationAnalysis io progressRegistry workspaceId stopProgressRenderer workspace

let runParallel (io: IO) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Sabota.WorkspaceParallel.runMutationAnalysis io progressRegistry stopProgressRenderer workspace

let run (io: IO) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    match executionModeForConfig workspace.Config with
    | WorkspaceExecutionMode.Serial ->
        let workspaceId = WorkspaceId(Guid.NewGuid())
        runSerial io progressRegistry workspaceId stopProgressRenderer workspace
    | WorkspaceExecutionMode.Parallel ->
        runParallel io progressRegistry stopProgressRenderer workspace
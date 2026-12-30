module Sabota.WorkspaceOrchestrator

open System
open Sabota.Types.MultiError
open Sabota.Types.MutationTypes
open Sabota.Model.Progress
open Sabota.Types.IoTypes
open Sabota.Types.WorkspaceTypes

type WorkspaceExecutionMode =
    | Serial
    | Parallel

let executionModeForConfig (config: ConfigDefaults) =
    if config.Parallelization then
        WorkspaceExecutionMode.Parallel
    else
        WorkspaceExecutionMode.Serial

let runSerial (io: IOS) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    Workspace.runMutationAnalysis io progressRegistry workspaceId stopProgressRenderer workspace

let runParallel (io: IOS) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    WorkspaceParallel.runMutationAnalysis io progressRegistry stopProgressRenderer workspace

let run (io: IOS) (progressRegistry: ProgressRegistry) (stopProgressRenderer: unit -> unit) (workspace: Workspace) : Result<RunResult, MultiError> =
    match executionModeForConfig workspace.Config with
    | WorkspaceExecutionMode.Serial ->
        let workspaceId = WorkspaceId(Guid.NewGuid())
        runSerial io progressRegistry workspaceId stopProgressRenderer workspace
    | WorkspaceExecutionMode.Parallel ->
        runParallel io progressRegistry stopProgressRenderer workspace
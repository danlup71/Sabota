module Sabota.Execution.WorkspaceOrchestrator

open System
open Sabota.Types.MutationTypes
open Sabota.Model.Progress
open Sabota.Types.IoTypes
open Sabota.Types.WorkspaceTypes
open Sabota.Execution.Workspace

let runSerial (io: IOS) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (workspace: Workspace) : MutationAnalysisExecution =
    runMutationAnalysis io progressRegistry workspaceId workspace

let runParallel (io: IOS) (progressRegistry: ProgressRegistry) (workspace: Workspace) : MutationAnalysisExecution =
    WorkspaceParallel.runMutationAnalysis io progressRegistry workspace

let run (io: IOS) (progressRegistry: ProgressRegistry) (workspace: Workspace) : MutationAnalysisExecution =
    if workspace.Config.Parallelization then
        runParallel io progressRegistry workspace
    else
        let workspaceId = WorkspaceId(Guid.NewGuid())
        runSerial io progressRegistry workspaceId workspace
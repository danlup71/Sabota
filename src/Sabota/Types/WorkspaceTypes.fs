module Sabota.WorkspaceTypes

open System
open Sabota.MutatorTypes
open Sabota.MutationTypes
open Sabota.VisitorTypes
open Sabota.Types.AliasTypes

type Workspace =
    { Folder : FileSystemPath
      Config: ConfigDefaults
      Target: FileTarget
    }

type MutationStatus =
    | Killed
    | Survived
    | BuildFailed
    | TimedOut
    
type MutationOutcome =
    {
        Status: MutationStatus
        Interpretation: string
    }

type MutationResult =
    {
        MutationId: int
        MutationType: MutationKind
        File: FileSystemPath
        Range: FSharp.Compiler.Text.Range
        Original: string
        Mutated: string
        Outcome: MutationOutcome
        PreviewOriginal: string
        PreviewMutated: string
        Link: string
    }


type RunResult =
    {
        runResult: MutationResult list
        executionTime: TimeSpan
    }
    
type MutationCategoryDiscovery =
    { Category: MutationCategory
      Files: SourceFileWithDiscoveredCandidates list }

type CategoryWorktree =
    { Folder: FileSystemPath
      SolutionDir: FileSystemPath
      TestProject: FileSystemPath }

type internal MutationAnalysisProgress =
    { TotalTests: Count
      mutable TestsCompleted: Count
      mutable TotalTestTime: TimeSpan }

type internal MutationAnalysisOverallProgress =
    { TotalCandidates: Count
      mutable AnalyzedCandidates: Count }

type WorkspaceId = WorkspaceId of Guid

type WorkspaceProgressOutcomeCounts =
    { BuildFailed: Count
      Killed: Count
      Survived: Count
      TimedOut: Count }

    static member empty() =
        { BuildFailed = 0
          Killed = 0
          Survived = 0
          TimedOut = 0 }

type WorkspaceProgressTotals =
    { CompletedCandidates: Count
      TotalCandidates: Count }

type WorkspaceProgressSnapshot
    (workspaceId: WorkspaceId,
     category: CategoryName,
     isBuilding: bool,
     isActive: bool,
     currentFile: FileSystemPath,
     currentMutation: string,
     completedCandidates: Count,
     totalCandidates: Count,
     outcomeCounts: WorkspaceProgressOutcomeCounts,
     runStartedAt: DateTimeOffset,
     elapsedBeforeStart: TimeSpan,
     lastUpdatedAt: DateTimeOffset,
     isComplete: bool) =

    do
        let totalCandidates = Count.create totalCandidates
        let completedCandidates = Count.create completedCandidates

        if completedCandidates > totalCandidates then
            invalidArg "completedCandidates" "Completed candidates must be between zero and the total candidate count."

        Count.create outcomeCounts.BuildFailed |> ignore
        Count.create outcomeCounts.Killed |> ignore
        Count.create outcomeCounts.Survived |> ignore
        Count.create outcomeCounts.TimedOut |> ignore

        if elapsedBeforeStart < TimeSpan.Zero then
            invalidArg "elapsedBeforeStart" "Elapsed time before progress tracking cannot be negative."

    member _.WorkspaceId = workspaceId
    member _.Category = category
    member _.IsBuilding = isBuilding
    member _.IsActive = isActive
    member _.CurrentFile = currentFile
    member _.CurrentMutation = currentMutation
    member _.CompletedCandidates = completedCandidates
    member _.TotalCandidates = totalCandidates
    member _.OutcomeCounts = outcomeCounts
    member _.RunStartedAt = runStartedAt
    member _.ElapsedBeforeStart = elapsedBeforeStart
    member _.LastUpdatedAt = lastUpdatedAt
    member _.IsComplete = isComplete

    member this.With
        (?category: CategoryName,
         ?isBuilding: bool,
         ?isActive: bool,
         ?currentFile: FileSystemPath,
         ?currentMutation: string,
         ?completedCandidates: Count,
         ?totalCandidates: Count,
         ?outcomeCounts: WorkspaceProgressOutcomeCounts,
         ?runStartedAt: DateTimeOffset,
         ?elapsedBeforeStart: TimeSpan,
         ?lastUpdatedAt: DateTimeOffset,
         ?isComplete: bool) =
        WorkspaceProgressSnapshot(
            workspaceId,
            defaultArg category this.Category,
            defaultArg isBuilding this.IsBuilding,
            defaultArg isActive this.IsActive,
            defaultArg currentFile this.CurrentFile,
            defaultArg currentMutation this.CurrentMutation,
            defaultArg completedCandidates this.CompletedCandidates,
            defaultArg totalCandidates this.TotalCandidates,
            defaultArg outcomeCounts this.OutcomeCounts,
            defaultArg runStartedAt this.RunStartedAt,
            defaultArg elapsedBeforeStart this.ElapsedBeforeStart,
            defaultArg lastUpdatedAt this.LastUpdatedAt,
            defaultArg isComplete this.IsComplete)
    
type internal WorkspaceDiscovery =
    { Summary: DiscoverySummary
      CategoryDiscoveries: MutationCategoryDiscovery list }    
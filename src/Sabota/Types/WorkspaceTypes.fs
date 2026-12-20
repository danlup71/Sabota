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
    { TotalTests: int
      mutable TestsCompleted: int
      mutable TotalTestTime: TimeSpan }

type internal MutationAnalysisOverallProgress =
    { TotalCandidates: int
      mutable AnalyzedCandidates: int }

type WorkspaceId = WorkspaceId of Guid

type WorkspaceProgressOutcomeCounts =
    { BuildFailed: int
      Killed: int
      Survived: int
      TimedOut: int }

type WorkspaceProgressTotals =
    { CompletedCandidates: int
      TotalCandidates: int }

type WorkspaceProgressSnapshot =
    { WorkspaceId: WorkspaceId
      Category: CategoryName
      IsBuilding: bool
      IsActive: bool
      CurrentFile: FileSystemPath
      CurrentMutation: string
      CompletedCandidates: int
      TotalCandidates: int
      OutcomeCounts: WorkspaceProgressOutcomeCounts
      RunStartedAt: DateTimeOffset
      ElapsedBeforeStart: TimeSpan
      LastUpdatedAt: DateTimeOffset
      IsComplete: bool }
    
type internal WorkspaceDiscovery =
    { Summary: DiscoverySummary
      CategoryDiscoveries: MutationCategoryDiscovery list }    
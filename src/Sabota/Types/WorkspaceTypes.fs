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
    
type internal WorkspaceDiscovery =
    { Summary: DiscoverySummary
      CategoryDiscoveries: MutationCategoryDiscovery list }    
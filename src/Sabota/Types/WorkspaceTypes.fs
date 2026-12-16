module Sabota.WorkspaceTypes

open System
open Sabota.MutatorTypes
open Sabota.MutationTypes
open Sabota.VisitorTypes

type Workspace =
    { Folder : string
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
        File: string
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
      Files: MutationFileDiscovery list }

type CategoryWorktree =
    { Folder: string
      SolutionDir: string
      TestProject: string }

type internal MutationAnalysisProgress =
    { TotalTests: int
      mutable TestsCompleted: int
      mutable TotalTestTime: TimeSpan }
    
type internal WorkspaceDiscovery =
    { Summary: DiscoverySummary
      CategoryDiscoveries: MutationCategoryDiscovery list }    
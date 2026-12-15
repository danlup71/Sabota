module Sabota.WorkspaceTypes

open System
open Sabota.MutatorTypes
open Sabota.MutationTypes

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
    { Summary: MutationDiscoverySummary
      CategoryDiscoveries: MutationCategoryDiscovery list }    
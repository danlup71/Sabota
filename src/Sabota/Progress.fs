module Sabota.Progress

open System
open System.Collections.Generic
open Sabota.FilesTypes
open Sabota.WorkspaceTypes

let private emptyOutcomeCounts =
    { BuildFailed = 0
      Killed = 0
      Survived = 0
      TimedOut = 0 }

let private validateSnapshot (snapshot: WorkspaceProgressSnapshot) =
    if snapshot.TotalCandidates < 0 then
        invalidArg "snapshot" "Total candidates cannot be negative."

    if snapshot.CompletedCandidates < 0 || snapshot.CompletedCandidates > snapshot.TotalCandidates then
        invalidArg "snapshot" "Completed candidates must be between zero and the total candidate count."

    let counts = snapshot.OutcomeCounts

    if counts.BuildFailed < 0 || counts.Killed < 0 || counts.Survived < 0 || counts.TimedOut < 0 then
        invalidArg "snapshot" "Outcome counts cannot be negative."

    if snapshot.ElapsedBeforeStart < TimeSpan.Zero then
        invalidArg "snapshot" "Elapsed time before progress tracking cannot be negative."

let private incrementOutcomeCount (outcome: RunnerOutcome) (counts: WorkspaceProgressOutcomeCounts) =
    match outcome with
    | RunnerOutcome.OutcomeBuildFailed -> { counts with BuildFailed = counts.BuildFailed + 1 }
    | RunnerOutcome.OutcomeBuildTimedOut
    | RunnerOutcome.OutcomeTestsTimedOut -> { counts with TimedOut = counts.TimedOut + 1 }
    | RunnerOutcome.OutcomeTestsFailed -> { counts with Killed = counts.Killed + 1 }
    | RunnerOutcome.OutcomeTestsPassed -> { counts with Survived = counts.Survived + 1 }

type ProgressRegistry() =
    let syncRoot = obj ()
    let snapshots = Dictionary<WorkspaceId, WorkspaceProgressSnapshot>()
    let mutable lastUpdatedAt = DateTimeOffset.MinValue

    let nextUpdateTimestamp () =
        let now = DateTimeOffset.UtcNow
        lastUpdatedAt <- if now > lastUpdatedAt then now else lastUpdatedAt.AddTicks 1L
        lastUpdatedAt

    member this.Register
        (workspaceId: WorkspaceId,
         totalCandidates: int,
         runStartedAt: DateTimeOffset,
         elapsedBeforeStart: TimeSpan) =
        this.RegisterCategory(workspaceId, "", totalCandidates, runStartedAt, elapsedBeforeStart)

    member _.RegisterCategory
        (workspaceId: WorkspaceId,
         category: string,
         totalCandidates: int,
         runStartedAt: DateTimeOffset,
         elapsedBeforeStart: TimeSpan) =
        let snapshot =
            { WorkspaceId = workspaceId
              Category = category
              IsBuilding = false
              IsActive = false
              CurrentFile = ""
              CurrentMutation = ""
              CompletedCandidates = 0
              TotalCandidates = totalCandidates
              OutcomeCounts = emptyOutcomeCounts
              RunStartedAt = runStartedAt
              ElapsedBeforeStart = elapsedBeforeStart
              LastUpdatedAt = DateTimeOffset.MinValue
              IsComplete = false }

        validateSnapshot snapshot

        lock syncRoot (fun () ->
            if snapshots.ContainsKey workspaceId then
                invalidOp $"Workspace {workspaceId} is already registered."

            snapshots.Add(workspaceId, { snapshot with LastUpdatedAt = nextUpdateTimestamp () }))

    member _.Update(workspaceId: WorkspaceId, updateSnapshot: WorkspaceProgressSnapshot -> WorkspaceProgressSnapshot) =
        lock syncRoot (fun () ->
            match snapshots.TryGetValue workspaceId with
            | true, current ->
                let updated = updateSnapshot current

                if updated.WorkspaceId <> workspaceId then
                    invalidArg "updateSnapshot" "A progress update cannot change the workspace ID."

                validateSnapshot updated
                snapshots[workspaceId] <- { updated with LastUpdatedAt = nextUpdateTimestamp () }
            | false, _ ->
                invalidOp $"Workspace {workspaceId} is not registered.")

    member this.RecordCandidateOutcome(workspaceId: WorkspaceId, outcome: RunnerOutcome) =
        this.Update(workspaceId, fun snapshot ->
            { snapshot with
                CompletedCandidates = snapshot.CompletedCandidates + 1
                OutcomeCounts = incrementOutcomeCount outcome snapshot.OutcomeCounts
                IsActive = true
                IsBuilding = false })

    member this.RecordBuildFailedMutations(workspaceId: WorkspaceId, count: int) =
        if count < 0 then
            invalidArg "count" "Build-failed mutation count cannot be negative."

        this.Update(workspaceId, fun snapshot ->
            { snapshot with
                CurrentMutation = "Build failures recorded"
                CompletedCandidates = snapshot.CompletedCandidates + count
                OutcomeCounts =
                    { snapshot.OutcomeCounts with
                        BuildFailed = snapshot.OutcomeCounts.BuildFailed + count }
                IsBuilding = false
                IsActive = true })

    member _.ReadSnapshot(workspaceId: WorkspaceId) =
        lock syncRoot (fun () ->
            match snapshots.TryGetValue workspaceId with
            | true, snapshot -> Some snapshot
            | false, _ -> None)

    member _.ReadSnapshots() =
        lock syncRoot (fun () -> snapshots.Values |> Seq.toList)

    member _.ReadTotals() =
        lock syncRoot (fun () ->
            let currentSnapshots = snapshots.Values |> Seq.toList
            { CompletedCandidates = currentSnapshots |> List.sumBy (fun snapshot -> snapshot.CompletedCandidates)
              TotalCandidates = currentSnapshots |> List.sumBy (fun snapshot -> snapshot.TotalCandidates) })

    member this.MarkCompleted(workspaceId: WorkspaceId) =
        this.Update(workspaceId, fun snapshot ->
            { snapshot with
                IsBuilding = false
                IsActive = false
                IsComplete = true })
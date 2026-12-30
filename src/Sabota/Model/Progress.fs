module Sabota.Model.Progress

open System
open System.Collections.Generic
open Sabota.Types.FilesTypes
open Sabota.Types.AliasTypes
open Sabota.Types.WorkspaceTypes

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
         totalCandidates: Count,
         runStartedAt: DateTimeOffset,
         elapsedBeforeStart: TimeSpan) =
        this.RegisterCategory(workspaceId, "", totalCandidates, runStartedAt, elapsedBeforeStart)

    member _.RegisterCategory
        (workspaceId: WorkspaceId,
         category: string,
         totalCandidates: Count,
         runStartedAt: DateTimeOffset,
         elapsedBeforeStart: TimeSpan) =
        let snapshot =
            WorkspaceProgressSnapshot(
                workspaceId = workspaceId,
                category = category,
                isBuilding = false,
                isActive = false,
                currentFile = "",
                currentMutation = "",
                completedCandidates = 0,
                totalCandidates = totalCandidates,
                outcomeCounts = WorkspaceProgressOutcomeCounts.empty(),
                runStartedAt = runStartedAt,
                elapsedBeforeStart = elapsedBeforeStart,
                lastUpdatedAt = DateTimeOffset.MinValue,
                isComplete = false)

        lock syncRoot (fun () ->
            if snapshots.ContainsKey workspaceId then
                invalidOp $"Workspace {workspaceId} is already registered."

            snapshots.Add(workspaceId, snapshot.With(?lastUpdatedAt = Some(nextUpdateTimestamp ()))))

    member _.Update(workspaceId: WorkspaceId, updateSnapshot: WorkspaceProgressSnapshot -> WorkspaceProgressSnapshot) =
        lock syncRoot (fun () ->
            match snapshots.TryGetValue workspaceId with
            | true, current ->
                let updated = updateSnapshot current

                if updated.WorkspaceId <> workspaceId then
                    invalidArg "updateSnapshot" "A progress update cannot change the workspace ID."

                snapshots[workspaceId] <- updated.With(?lastUpdatedAt = Some(nextUpdateTimestamp ()))
            | false, _ ->
                invalidOp $"Workspace {workspaceId} is not registered.")

    member this.RecordCandidateOutcome(workspaceId: WorkspaceId, outcome: RunnerOutcome) =
        this.Update(workspaceId, fun snapshot ->
            snapshot.With(
                ?completedCandidates = Some(snapshot.CompletedCandidates + 1),
                ?outcomeCounts = Some(incrementOutcomeCount outcome snapshot.OutcomeCounts),
                ?isActive = Some true,
                ?isBuilding = Some false))

    member this.RecordBuildFailedMutations(workspaceId: WorkspaceId, count: Count) =
        let count = Count.create count

        this.Update(workspaceId, fun snapshot ->
            snapshot.With(
                ?currentMutation = Some "Build failures recorded",
                ?completedCandidates = Some(snapshot.CompletedCandidates + count),
                ?outcomeCounts =
                    Some
                        { snapshot.OutcomeCounts with
                            BuildFailed = snapshot.OutcomeCounts.BuildFailed + count },
                ?isBuilding = Some false,
                ?isActive = Some true))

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
            { CompletedCandidates = currentSnapshots |> List.sumBy (fun snapshot -> snapshot.CompletedCandidates) |> Count.create
              TotalCandidates = currentSnapshots |> List.sumBy (fun snapshot -> snapshot.TotalCandidates) |> Count.create })

    member this.MarkCompleted(workspaceId: WorkspaceId) =
        this.Update(workspaceId, fun snapshot ->
            snapshot.With(?isBuilding = Some false, ?isActive = Some false, ?isComplete = Some true))
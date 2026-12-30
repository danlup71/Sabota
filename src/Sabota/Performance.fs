module Sabota.Performance

open System
open System.Diagnostics
open Sabota.Types.AliasTypes
open Sabota.Types.PerformanceTypes


/// Create a new empty timing collector
let instrumentCreateTimeCollector () : TimingCollector =
    { entries = ResizeArray() }

let instrumentMergeTimingCollectors (collectors: TimingCollector list) : TimingCollector =
    mergeTimingCollectors collectors

/// Record a completed phase with its elapsed time
let record (collector : TimingCollector) (phase : string) (elapsed : TimeSpan) : unit =
    collector.entries.Add({ Phase = phase; Elapsed = elapsed })

/// Stop a stopwatch and record the phase
let instrumentStopAndRecord (collector : TimingCollector) (phase : string) (sw : Stopwatch) : TimeSpan =
    sw.Stop()
    record collector phase sw.Elapsed
    sw.Elapsed

/// Group recorded timings by phase and return summary data.
let private summarizePhases (entries: TimingEntry list) : TimingPhaseSummary list =
    entries
    |> Seq.groupBy (fun e -> e.Phase)
    |> Seq.map (fun (phase, group) ->
        let count = group |> Seq.length |> Count.create
        let total = group |> Seq.fold (fun acc e -> acc + e.Elapsed) TimeSpan.Zero
        let average = TimeSpan.FromTicks(total.Ticks / int64 count)
        { Phase = phase
          Count = count
          Total = total
          Average = average })
    |> Seq.sortBy (fun phase -> -phase.Total.TotalMilliseconds)
    |> Seq.toList

/// Return an aggregate of the completed measurements for presentation.
let createTimingSummary (collector: TimingCollector) (overallElapsed: TimeSpan) : TimingSummary =
    let entries = collector.entries |> Seq.toList
    let phases = summarizePhases entries
    let measuredTotal = phases |> List.fold (fun total phase -> total + phase.Total) TimeSpan.Zero
    let unmeasuredOverhead = max TimeSpan.Zero (overallElapsed - measuredTotal)

    { OverallElapsed = overallElapsed
      Phases = phases
      UnmeasuredOverhead = unmeasuredOverhead }

let instrumentStartTracking() =
    Stopwatch.StartNew()
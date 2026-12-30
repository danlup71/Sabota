module Sabota.Types.PerformanceTypes

open System
open Sabota.Types.AliasTypes

/// A single timed phase entry
type TimingEntry = {
    Phase : string
    Elapsed : TimeSpan
}

/// Collects timing entries for a single run of mutation analysis
type TimingCollector = {
    entries : ResizeArray<TimingEntry>
}

type TimingPhaseSummary =
    { Phase: string
      Count: Count
      Total: TimeSpan
      Average: TimeSpan }

type TimingSummary =
    { OverallElapsed: TimeSpan
      Phases: TimingPhaseSummary list
      UnmeasuredOverhead: TimeSpan }

let mergeTimingCollectors (collectors: TimingCollector list) =
    let mergedEntries = ResizeArray<TimingEntry>()
    collectors |> List.iter (fun collector -> mergedEntries.AddRange collector.entries)
    { entries = mergedEntries }
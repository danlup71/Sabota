module Sabota.PerformanceTypes

open System

/// A single timed phase entry
type TimingEntry = {
    Phase : string
    Elapsed : TimeSpan
}

/// Collects timing entries for a single run of mutation analysis
type TimingCollector = {
    entries : ResizeArray<TimingEntry>
}
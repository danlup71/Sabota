module Sabota.Model.KernelFunctions

open System

let stringToOption (value : string) : string option =
    if String.IsNullOrEmpty value then
        None
    else
        Some value

let humanizeSeconds (totalSeconds : double) : string =
    let secs = int64 totalSeconds
    let h = secs / 3600L
    let m = (secs % 3600L) / 60L
    let s = secs % 60L
    match h, m, s with
    | 0L, 0L, _ -> $"{s}s"
    | 0L, _, _ -> $"{m}m {s}s"
    | _, _, _ -> $"{h}h {m}m {s}s"
    
let timestamp () : string =
    let now = DateTime.Now
    sprintf "[%02d:%02d:%02d.%03d]" now.Hour now.Minute now.Second (now.Millisecond / 10)
    
let createCsv (values: int list) =
    String.Join(", ", values)
        
type ResultBuilder() =
    member _.Bind(value, f) = Result.bind f value
    member _.Return(value) = Ok value
    member _.ReturnFrom(value) = value

let result = ResultBuilder()        
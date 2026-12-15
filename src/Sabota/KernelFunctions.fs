module Sabota.KernelFunctions

open System
open System.IO

let stringToOption (value : string) : string option =
    if String.IsNullOrEmpty value then
        None
    else
        Some value

let resolvePathRelativeToConfig (configPath : string) (path : string) : string =
    let configDir =
        match Path.GetDirectoryName configPath with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    path.Split(',')
    |> Array.map _.Trim()
    |> Array.map (fun p ->
        // If the path contains a rooted path (e.g., "-d C:\path"), extract it
        let separators : char array = [|' '; '\t'|]
        let parts = p.Split(separators, StringSplitOptions.RemoveEmptyEntries)
        let rootedPart =
            parts
            |> Array.tryFind (fun (part : string) -> Path.IsPathRooted part)
        match rootedPart with
        | Some rooted -> Path.GetFullPath rooted
        | None ->
            if Path.IsPathRooted p then
                Path.GetFullPath p
            else
                Path.GetFullPath (Path.Combine(configDir, p))
    )
    |> String.concat ","
    
let formatSecondsToTime (totalSeconds : double) : string =
    let secs = int64 totalSeconds
    let h = secs / 3600L
    let m = (secs % 3600L) / 60L
    let s = secs % 60L
    match h, m, s with
    | 0L, 0L, _ -> $"{s}s"
    | 0L, _, _ -> $"{m}m {s}s"
    | _, _, _ -> $"{h}h {m}m {s}s"
    
let printColor (color: ConsoleColor) text : 'a =
    Console.ForegroundColor <- color
    let result = printfn text
    Console.ResetColor()
    result

let timestamp () : string =
    let now = DateTime.Now
    sprintf "[%02d:%02d:%02d.%03d]" now.Hour now.Minute now.Second (now.Millisecond / 10)
    
let createCsv (runtimeIndexes: int list) =
    String.Join(", ", runtimeIndexes)
        
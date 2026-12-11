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
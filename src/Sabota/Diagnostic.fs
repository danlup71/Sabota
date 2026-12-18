module Sabota.Diagnostic

open System
open System.IO
open Sabota.CompilerDiagnostics
open Sabota.CompilerDiagnosticsTypes
open Sabota.Files
open Sabota.DiagnosticTypes
open Sabota.Types.IO

let diagnosticPathMatchesWithIO (io: IO) (workingDirectory: string) (diagnosticPath: string) (mappedPath: string) =
    let diagnosticFullPath = normalizePathWithIO io workingDirectory diagnosticPath
    let mappedFullPath = normalizePathWithIO io workingDirectory mappedPath
    not (String.IsNullOrEmpty diagnosticFullPath)
    && String.Equals(diagnosticFullPath, mappedFullPath, StringComparison.OrdinalIgnoreCase)

let diagnosticPathMatches (workingDirectory: string) (diagnosticPath: string) (mappedPath: string) =
    diagnosticPathMatchesWithIO system workingDirectory diagnosticPath mappedPath

let sourceOffsetForDiagnostic (source: string) (line: int) (column: int) =
    let lines = source.Split('\n')
    if line < 1 || line > lines.Length then
        None
    else
        let lineIndex = line - 1
        let lineText = lines[lineIndex]
        let lineLength = if lineText.EndsWith('\r') then lineText.Length - 1 else lineText.Length
        if column < 0 || column > lineLength then
            None
        else
            let precedingLength =
                lines
                |> Array.take lineIndex
                |> Array.sumBy (fun text -> text.Length + 1)
            Some(precedingLength + column)

let attributeCompilerDiagnosticWithIO (io: IO) (workingDirectory: string) (sourceMaps: RewrittenMutationSourceMap list) (diagnostic: CompilerDiagnostic) : CompilerDiagnosticAttribution =
    let exactPathMatches =
        sourceMaps
        |> List.filter (fun sourceMap -> diagnosticPathMatchesWithIO io workingDirectory diagnostic.FilePath sourceMap.File)

    let candidateFileMaps =
        match exactPathMatches with
        | [] ->
            let diagnosticFileName = io.Path.GetFileName diagnostic.FilePath
            sourceMaps
            |> List.filter (fun sourceMap ->
                String.Equals(io.Path.GetFileName sourceMap.File, diagnosticFileName, StringComparison.OrdinalIgnoreCase))
        | matches -> matches

    match candidateFileMaps with
    | [] -> UnmappedDiagnostic
    | [ sourceMap ] ->
        let possibleColumns =
            [ diagnostic.StartColumn - 1; diagnostic.StartColumn ]
            |> List.filter (fun column -> column >= 0)
            |> List.distinct

        let diagnosticOffsets =
            possibleColumns
            |> List.choose (sourceOffsetForDiagnostic sourceMap.RewrittenSource.Source diagnostic.StartLine)

        let matchingIndexes =
            sourceMap.RewrittenSource.CandidateLocations
            |> List.filter (fun location ->
                diagnosticOffsets
                |> List.exists (fun offset -> offset >= location.StartOffset && offset < location.EndOffset))
            |> List.map _.ActivationId
            |> List.distinct

        match matchingIndexes with
        | [ runtimeIndex ] -> AttributedToCandidate runtimeIndex
        | [] -> UnmappedDiagnostic
        | indexes ->
            let runtimeIndexes = String.Join(", ", indexes)
            AmbiguousDiagnostic $"Diagnostic location overlaps runtime indexes {runtimeIndexes}."
    | matches ->
        let matchedFiles = matches |> List.map _.File |> String.concat ", "
        AmbiguousDiagnostic $"Diagnostic file '{diagnostic.FilePath}' matches multiple rewritten files: {matchedFiles}."

let attributeCompilerDiagnostic (workingDirectory: string) (sourceMaps: RewrittenMutationSourceMap list) (diagnostic: CompilerDiagnostic) : CompilerDiagnosticAttribution =
    attributeCompilerDiagnosticWithIO system workingDirectory sourceMaps diagnostic
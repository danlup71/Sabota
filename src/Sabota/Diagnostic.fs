module Sabota.Diagnostic

open System
open System.IO
open Sabota.CompilerDiagnostics
open Sabota.Files
open Sabota.MutationTypes
open Sabota.Mutator

type GeneratedMutationSourceMap =
    { File: string
      InstrumentedFile: InstrumentedMutationFile }

type CompilerDiagnosticAttribution =
    | AttributedToCandidate of int
    | UnmappedDiagnostic
    | AmbiguousDiagnostic of string

let diagnosticPathMatches (workingDirectory: string) (diagnosticPath: string) (mappedPath: string) =
    let diagnosticFullPath = normalizePath workingDirectory diagnosticPath
    let mappedFullPath = normalizePath workingDirectory mappedPath
    not (String.IsNullOrEmpty diagnosticFullPath)
    && String.Equals(diagnosticFullPath, mappedFullPath, StringComparison.OrdinalIgnoreCase)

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

let attributeCompilerDiagnostic (workingDirectory: string) (sourceMaps: GeneratedMutationSourceMap list) (diagnostic: CompilerDiagnostic) : CompilerDiagnosticAttribution =
    let exactPathMatches =
        sourceMaps
        |> List.filter (fun sourceMap -> diagnosticPathMatches workingDirectory diagnostic.FilePath sourceMap.File)

    let candidateFileMaps =
        match exactPathMatches with
        | [] ->
            let diagnosticFileName = Path.GetFileName diagnostic.FilePath
            sourceMaps
            |> List.filter (fun sourceMap ->
                String.Equals(Path.GetFileName sourceMap.File, diagnosticFileName, StringComparison.OrdinalIgnoreCase))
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
            |> List.choose (sourceOffsetForDiagnostic sourceMap.InstrumentedFile.Source diagnostic.StartLine)

        let matchingIndexes =
            sourceMap.InstrumentedFile.CandidateLocations
            |> List.filter (fun location ->
                diagnosticOffsets
                |> List.exists (fun offset -> offset >= location.StartOffset && offset < location.EndOffset))
            |> List.map _.RuntimeIndex
            |> List.distinct

        match matchingIndexes with
        | [ runtimeIndex ] -> AttributedToCandidate runtimeIndex
        | [] -> UnmappedDiagnostic
        | indexes ->
            let runtimeIndexes = String.Join(", ", indexes)
            AmbiguousDiagnostic $"Diagnostic location overlaps runtime indexes {runtimeIndexes}."
    | matches ->
        let matchedFiles = matches |> List.map _.File |> String.concat ", "
        AmbiguousDiagnostic $"Diagnostic file '{diagnostic.FilePath}' matches multiple instrumented files: {matchedFiles}."
module Sabota.Execution.Diagnostic

open System
open Sabota.Types.CompilerDiagnosticsTypes
open Sabota.Types.DiagnosticTypes
open Sabota.Types.IoTypes
open Sabota.Infrastructure.Files

let private diagnosticPathMatches (io: IOS) (workingDirectory: string) (diagnosticPath: string) (mappedPath: string) =
    let diagnosticFullPath = normalizePath io workingDirectory diagnosticPath
    let mappedFullPath = normalizePath io workingDirectory mappedPath
    not (String.IsNullOrEmpty diagnosticFullPath)
    && String.Equals(diagnosticFullPath, mappedFullPath, StringComparison.OrdinalIgnoreCase)

let private sourceOffsetForDiagnostic (source: string) (line: int) (column: int) =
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

// TODO danlup
(* 
Identifies which rewritten source file produced a compiler diagnostic.
Converts the compiler's line/column information into source offsets.
Matches those offsets against instrumented mutation locations.
Determines whether the diagnostic belongs to:
One mutation
Multiple possible mutations
No identifiable mutation

That's compiler diagnostic attribution, a genuine Sabota capability.
*)
let attributeCompilerDiagnostic (io: IOS) (workingDirectory: string) (sourceMaps: RewrittenMutationSourceMap list) (diagnostic: CompilerDiagnostic) : CompilerDiagnosticAttribution =
    let exactPathMatches =
        sourceMaps
        |> List.filter (fun sourceMap -> diagnosticPathMatches io workingDirectory diagnostic.FilePath sourceMap.File)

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

// TODO danlup
(*
One observation about the code

This part deserves attention:

let possibleColumns =
    [ diagnostic.StartColumn - 1; diagnostic.StartColumn ]

It tries two possible column offsets.

That's a pragmatic workaround, presumably for differences in column indexing conventions.

But it introduces ambiguity into attribution.

If FCS diagnostics have a known column convention, I'd prefer converting that convention explicitly rather than checking both positions.

Likewise, falling back to filename-only matching could associate a diagnostic with the wrong file when different directories contain identically named source files.

Neither necessarily means the implementation is wrong, but both deserve tests.
*)
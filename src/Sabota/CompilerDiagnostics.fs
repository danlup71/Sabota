module Sabota.CompilerDiagnostics

open System
open System.Globalization
open System.IO
open FSharp.Compiler.CodeAnalysis
open Sabota.Console
open Sabota.Types.AliasTypes
open Sabota.CompilerDiagnosticsTypes
open Sabota.Types.IO

let private checker = FSharpChecker.Create()

let parseFile (file: FilePath) (source: SourceCode) =
    let parsingOptions =
        { FSharpParsingOptions.Default with
            SourceFiles = [| file |] }

    checker.ParseFile(
        file,
        FSharp.Compiler.Text.SourceText.ofString source,
        parsingOptions)
    |> Async.RunSynchronously

/// parse again to get the type of the arguments of an operation i.e. to distinguish sum and concatenation 
let tryTypeCheckSourceForMutationDiscoveryWithIO (io: IO) (file: FilePath) (source: SourceCode) =
    try
        let scriptFile = io.Path.ChangeExtension file ".fsx"
        let sourceText = FSharp.Compiler.Text.SourceText.ofString source

        let projectOptions, _ =
            checker.GetProjectOptionsFromScript(scriptFile, sourceText, assumeDotNetFramework = false)
            |> Async.RunSynchronously

        let _, checkAnswer =
            checker.ParseAndCheckFileInProject(scriptFile, 0, sourceText, projectOptions)
            |> Async.RunSynchronously

        match checkAnswer with
        | FSharpCheckFileAnswer.Succeeded checkResults -> Some checkResults
        | FSharpCheckFileAnswer.Aborted ->
            estdPrint $"Unable to type-check %s{file}; arithmetic mutation candidates are excluded."
            None
    with error ->
        estdPrint $"Unable to type-check %s{file}: %s{error.Message}; arithmetic mutation candidates are excluded."
        None

let tryTypeCheckSourceForMutationDiscovery (file: FilePath) (source: SourceCode) =
    tryTypeCheckSourceForMutationDiscoveryWithIO system file source

type private CompilerDiagnosticParser =
    static member private TryParseInteger(value: string) =
        if String.IsNullOrEmpty value || not (value |> Seq.forall Char.IsAsciiDigit) then
            None
        else
            match Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, parsed -> Some parsed
            | false, _ -> None

    static member private TryParseCoordinatePair(value: string) =
        let commaIndex = value.IndexOf(',')
        if commaIndex <= 0 || commaIndex = value.Length - 1 || value.IndexOf(',', commaIndex + 1) >= 0 then
            None
        else
            match
                CompilerDiagnosticParser.TryParseInteger(value.Substring(0, commaIndex)),
                CompilerDiagnosticParser.TryParseInteger(value.Substring(commaIndex + 1))
            with
            | Some line, Some column -> Some(line, column)
            | _ -> None

    static member private IsValidCode(code: string) =
        let firstDigit = code |> Seq.tryFindIndex Char.IsAsciiDigit
        match firstDigit with
        | Some index when index > 0 && index < code.Length ->
            (code |> Seq.take index |> Seq.forall Char.IsAsciiLetter)
            && (code |> Seq.skip index |> Seq.forall Char.IsAsciiDigit)
        | _ -> false

    static member TryParse(line: string) : CompilerDiagnostic option =
        if String.IsNullOrWhiteSpace line then
            None
        else
            let line = line.Trim()

            let rec findSeverityMarker (searchFrom: int) =
                let colonIndex = line.IndexOf(':', searchFrom)
                if colonIndex < 0 then
                    None
                else
                    let afterColon = line.Substring(colonIndex + 1).TrimStart()
                    if afterColon.StartsWith("error", StringComparison.OrdinalIgnoreCase)
                       && afterColon.Length > 5
                       && Char.IsWhiteSpace afterColon[5] then
                        Some(colonIndex, afterColon.Substring(0, 5), 5)
                    elif afterColon.StartsWith("warning", StringComparison.OrdinalIgnoreCase)
                         && afterColon.Length > 7
                         && Char.IsWhiteSpace afterColon[7] then
                        Some(colonIndex, afterColon.Substring(0, 7), 7)
                    else
                        findSeverityMarker (colonIndex + 1)

            match findSeverityMarker 0 with
            | None -> None
            | Some(severityColonIndex, severity, severityLength) ->
                let prefix = line.Substring(0, severityColonIndex)
                let afterSeverity = line.Substring(severityColonIndex + 1).TrimStart().Substring(severityLength).TrimStart()
                let codeColon = afterSeverity.IndexOf(':')

                if codeColon <= 0 then
                    None
                else
                    let code = afterSeverity.Substring(0, codeColon)
                    if not (CompilerDiagnosticParser.IsValidCode code) then
                        None
                    else
                        let endCoordinates =
                            let rangeMarkerIndex = prefix.LastIndexOf("-(", StringComparison.Ordinal)
                            if rangeMarkerIndex > 0 && prefix[rangeMarkerIndex - 1] = ')' then
                                let coordinateLength = prefix.Length - rangeMarkerIndex - 3
                                let coordinates = prefix.Substring(rangeMarkerIndex + 2, coordinateLength)
                                CompilerDiagnosticParser.TryParseCoordinatePair coordinates
                                |> Option.map (fun (line, column) -> rangeMarkerIndex - 1, Some line, Some column)
                            elif prefix.Length > 0 && prefix[prefix.Length - 1] = ')' then
                                Some(prefix.Length - 1, None, None)
                            else
                                None

                        match endCoordinates with
                        | None -> None
                        | Some(startCloseIndex, endLine, endColumn) ->
                            let startOpenIndex = prefix.LastIndexOf('(', startCloseIndex)
                            if startOpenIndex <= 0 then
                                None
                            else
                                let startCoordinates = prefix.Substring(startOpenIndex + 1, startCloseIndex - startOpenIndex - 1)
                                match CompilerDiagnosticParser.TryParseCoordinatePair startCoordinates with
                                | None -> None
                                | Some(startLine, startColumn) ->
                                    Some
                                        { FilePath = prefix.Substring(0, startOpenIndex)
                                          StartLine = startLine
                                          StartColumn = startColumn
                                          EndLine = endLine
                                          EndColumn = endColumn
                                          Severity = severity
                                          Code = code
                                          Message = afterSeverity.Substring(codeColon + 1).TrimStart()
                                          RawText = line }

let parseCompilerDiagnostics (output: string) : CompilerDiagnostic list =
    output.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
    |> Array.choose CompilerDiagnosticParser.TryParse
    |> Array.toList
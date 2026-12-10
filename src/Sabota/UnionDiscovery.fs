module Sabota.UnionDiscovery

open System.IO
open System.Text.RegularExpressions
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
open Sabota.MutationTypes

let private getTextForRange (source: string) (r: range) =
    let lines = source.Split('\n')
    let startLine = r.StartLine - 1
    let endLine = r.EndLine - 1

    if startLine = endLine then
        let line = lines[startLine]
        line.Substring(r.StartColumn, r.EndColumn - r.StartColumn)
    else
        let firstPart = lines[startLine].Substring(r.StartColumn)
        let middleParts =
            [ for lineIndex in startLine + 1 .. endLine - 1 do
                  yield lines[lineIndex] ]
        let lastPart = lines[endLine].Substring(0, r.EndColumn)
        String.concat "\n" (firstPart :: middleParts @ [ lastPart ])

let private normalizePayloadType (payloadType: string) =
    payloadType
    |> fun text -> Regex.Replace(text.Trim(), @"\s+", " ")
    |> fun text -> Regex.Replace(text, @"\s*([*(),<>\[\]])\s*", "$1")
    |> fun text -> Regex.Replace(text, @"\s*->\s*", "->")

let private discoverUnionCasesInParsedInput (source: string) (parsedInput: ParsedInput) : DiscoveredUnionCase list =
    let rec visitTypeDefn (typeDefn: SynTypeDefn) =
        match typeDefn with
        | SynTypeDefn(
            typeInfo = SynComponentInfo(_, _, _, typeLongId, _, _, _, _)
            typeRepr = SynTypeDefnRepr.Simple(SynTypeDefnSimpleRepr.Union(_, unionCases, _), _)
          ) ->
            let typeName = typeLongId |> List.map _.idText |> String.concat "."
            unionCases
            |> List.map (fun (SynUnionCase(ident = SynIdent(ident, _); caseType = caseType)) ->
                let payloadTypes =
                    match caseType with
                    | SynUnionCaseKind.Fields fields ->
                        fields
                        |> List.map (fun (SynField(fieldType = fieldType)) ->
                            fieldType.Range
                            |> getTextForRange source
                            |> normalizePayloadType)
                        |> function
                            | [] -> None
                            | types -> Some types
                    | SynUnionCaseKind.FullType(fullType = fullType) ->
                        Some [ fullType.Range |> getTextForRange source |> normalizePayloadType ]
                { UnionTypeName = typeName
                  Name = $"{typeName}.{ident.idText}"
                  Original = ident.idText
                  PayloadTypes = payloadTypes })
        | _ -> []

    let rec visitDecl (decl: SynModuleDecl) =
        match decl with
        | SynModuleDecl.Types(typeDefns = typeDefns) -> typeDefns |> List.collect visitTypeDefn
        | SynModuleDecl.NestedModule(decls = decls) -> decls |> List.collect visitDecl
        | _ -> []

    match parsedInput with
    | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) ->
        modules
        |> List.collect (fun (SynModuleOrNamespace(decls = decls)) -> decls |> List.collect visitDecl)
    | ParsedInput.SigFile _ -> []

/// Discover discriminated-union cases declared in the selected F# source files.
let discoverUnionCases (files: string list) : DiscoveredUnionCase list =
    let checker = FSharpChecker.Create()

    files
    |> List.filter File.Exists
    |> List.collect (fun file ->
        let source = File.ReadAllText file
        let parsingOptions = { FSharpParsingOptions.Default with SourceFiles = [| file |] }
        checker.ParseFile(file, SourceText.ofString source, parsingOptions)
        |> Async.RunSynchronously
        |> _.ParseTree
        |> discoverUnionCasesInParsedInput source)
    |> List.distinctBy _.Name
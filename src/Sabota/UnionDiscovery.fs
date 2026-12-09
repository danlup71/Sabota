module Sabota.UnionDiscovery

open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
open Sabota.MutationTypes

let private discoverUnionCasesInParsedInput (parsedInput: ParsedInput) : DiscoveredUnionCase list =
    let rec visitTypeDefn (typeDefn: SynTypeDefn) =
        match typeDefn with
        | SynTypeDefn(
            typeInfo = SynComponentInfo(_, _, _, typeLongId, _, _, _, _)
            typeRepr = SynTypeDefnRepr.Simple(SynTypeDefnSimpleRepr.Union(_, unionCases, _), _)
          ) ->
            let typeName = typeLongId |> List.map _.idText |> String.concat "."
            unionCases
            |> List.map (fun (SynUnionCase(ident = SynIdent(ident, _))) ->
                { UnionTypeName = typeName
                  Name = $"{typeName}.{ident.idText}"
                  Original = ident.idText })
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
        |> discoverUnionCasesInParsedInput)
    |> List.distinctBy _.Name
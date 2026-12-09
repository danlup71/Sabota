module Tests._005_MutationTypesConsistency

open System
open Sabota.MutationTypes
open Sabota.MuationDefinitions
open Sabota.Report
open Xunit
open Microsoft.FSharp.Reflection
open TestApp

let findMutationCandidates = Sabota.Visitor.findMutationCandidates Map.empty

[<Fact>]
let ``01. all mutation kinds have a category mapping`` () =
    // Arrange
    Stub.AllMutationKinds
    // Act & Assert
    |> List.iter (fun kind ->
        getCategory kind
        |> TestApp.Assert_Category_InList Stub.AllMutationCategories
        |> ignore)

[<Fact>]
let ``02. all mutation categories have at least one kind`` () =
    // Arrange 
    let coveredCategories = Stub.AllMutationKinds |> List.map getCategory |> List.distinct
    // Act & Assert
    Stub.AllMutationCategories
    |> List.iter (fun category ->
        category |> TestApp.Assert_Category_InList coveredCategories
        |> ignore)

[<Fact>]
let ``03. all mutation kinds have a definition`` () =
    // Arrange
    Stub.AllMutationKinds
    // Act & Assert
    |> List.iter (fun kind ->
        getDefinition Map.empty kind
        |> TestApp.Assert_Mutation_Definition_NonEmpty
        |> ignore)

[<Fact>]
let ``04. all mutation kinds have a report label`` () =
    // Arrange
    Stub.AllMutationKinds
    // Act & Assert
    |> List.iter (fun kind ->
        mutationKindLabel kind
        |> TestApp.Assert_Mutation_Label_NonEmpty
        |> ignore)

[<Fact>]
let ``05. mutation kinds count matches type definition`` () =
    // Arrange
    let kinds = Stub.AllMutationKinds
    
    // Act
    let duCases = FSharpType.GetUnionCases(typeof<BuiltInMutation>)
    let duCount = duCases.Length
    
    // Assert
    Assert.Equal(duCount, kinds.Length)

[<Fact>]
let ``06. mutation category constructors include one custom category beyond built-in categories`` () =
    // Arrange
    let categories = Stub.AllMutationCategories
    
    // Act
    let duCases = FSharpType.GetUnionCases(typeof<MutationCategory>)
    let duCount = duCases.Length
    
    // Assert
    Assert.Equal(duCount, categories.Length + 1)

[<Fact>]
let ``07. when a custom mutation kind is categorized, its name identifies the category`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act
    getCategory kind
    // Assert
    |> TestApp.Assert_Category_Equal (MutationCategory.Custom Stub.CustomMutationKindName)
    |> ignore

[<Fact>]
let ``08. when a custom mutation kind is displayed, its name is used as the label`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act
    mutationKindLabel kind
    // Assert
    |> TestApp.Assert_Mutation_Label_Equal $"Custom: {Stub.CustomMutationKindName}"
    |> ignore

[<Fact>]
let ``09. when a custom mutation kind matches a definition key, lookup returns its definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act
    kind
    |> getDefinition Stub.CustomMutationDefinitions
    // Assert
    |> TestApp.Assert_Mutation_Definition_Equal Stub.CustomMutationDefinition
    |> ignore

[<Fact>]
let ``10. when a custom candidate has a matching definition key, enrichment applies its definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName
    let candidate =
        TestApp.parseSource "let flag = true"
        |> findMutationCandidates [ MutationCategory.Boolean ] Stub.CustomFsName
        |> List.head
        |> fun candidate -> { candidate with Kind = kind }

    // Act
    candidate
    |> enrich Stub.CustomMutationDefinitions
    // Assert
    |> TestApp.Assert_Enriched_Original Stub.CustomMutationDefinition.Original
    |> TestApp.Assert_Enriched_Replacement Stub.CustomMutationDefinition.Replacement
    |> TestApp.Assert_Enriched_SurvivorInterpretation Stub.CustomMutationDefinition.SurvivorInterpretation
    |> ignore

[<Fact>]
let ``11. when a custom mutation kind has no matching definition key, lookup reports the missing definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act & Assert
    kind
    |> TestApp.Assert_CustomMutationDefinition_Unregistered Map.empty
    |> ignore

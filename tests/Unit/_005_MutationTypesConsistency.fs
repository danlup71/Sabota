module Tests._005_MutationTypesConsistency

open System
open Sabota.MutationTypes
open Sabota.MuationDefinitions
open Sabota.Report
open Xunit
open Microsoft.FSharp.Reflection
open TestApp

let findMutationCandidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories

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
let ``03. built-in categories have distinct selector variables and custom mutations share one`` () =
    let builtInMappings: (MutationCategory * string) list =
        [ Equality, "SABOTA_EQUALITY"
          RelationalBoundary, "SABOTA_RELATIONAL_BOUNDARY"
          RelationalReversal, "SABOTA_RELATIONAL_REVERSAL"
          Boolean, "SABOTA_BOOLEAN"
          Arithmetic, "SABOTA_ARITHMETIC"
          Conditional, "SABOTA_CONDITIONAL"
          Option, "SABOTA_OPTION"
          ReturnListValue, "SABOTA_RETURN_LIST_VALUE"
          ControlFlow, "SABOTA_CONTROL_FLOW" ]

    let customKinds =
        [ MutationKind.Custom "custom-name"
          MutationKind.Custom "custom_name" ]

    for category, expectedName in builtInMappings do
        Assert.Equal(expectedName, getMutationSelectorEnvironmentVariableName category)

    let builtInSelectorNames = builtInMappings |> List.map snd
    Assert.Equal(builtInSelectorNames.Length, builtInSelectorNames |> List.distinct |> List.length)

    let customCategories = customKinds |> List.map getCategory
    Assert.Equal<MutationCategory list>([ MutationCategory.Custom; MutationCategory.Custom ], customCategories)
    Assert.Equal(1, customCategories |> List.distinct |> List.length)
    let customSelectorNames = customCategories |> List.map getMutationSelectorEnvironmentVariableName
    Assert.All(customSelectorNames, fun name -> Assert.Equal("SABOTA_CUSTOM", name))
    Assert.DoesNotContain("SABOTA_CUSTOM", builtInSelectorNames)

[<Fact>]
let ``04. all mutation kinds have a definition`` () =
    // Arrange
    Stub.AllMutationKinds
    // Act & Assert
    |> List.iter (fun kind ->
        getDefinition Map.empty kind
        |> TestApp.Assert_Mutation_Definition_NonEmpty
        |> ignore)

[<Fact>]
let ``05. all mutation kinds have a report label`` () =
    // Arrange
    Stub.AllMutationKinds
    // Act & Assert
    |> List.iter (fun kind ->
        mutationKindLabel kind
        |> TestApp.Assert_Mutation_Label_NonEmpty
        |> ignore)

[<Fact>]
let ``06. mutation kinds count matches type definition`` () =
    // Arrange
    let kinds = Stub.AllMutationKinds
    
    // Act
    let duCases = FSharpType.GetUnionCases(typeof<BuiltInMutation>)
    let duCount = duCases.Length
    
    // Assert
    Assert.Equal(duCount, kinds.Length)

[<Fact>]
let ``07. mutation category constructors include one custom category beyond built-in categories`` () =
    // Arrange
    let categories = Stub.AllMutationCategories
    
    // Act
    let duCases = FSharpType.GetUnionCases(typeof<MutationCategory>)
    let duCount = duCases.Length
    
    // Assert
    Assert.Equal(duCount, categories.Length + 1)

[<Fact>]
let ``08. custom mutation names map to the single custom category`` () =
    // Arrange
    let kinds =
        [ MutationKind.Custom Stub.CustomMutationKindName
          MutationKind.Custom "AnotherCustomMutation" ]

    // Act
    let categories = kinds |> List.map getCategory

    // Assert
    Assert.Equal<MutationCategory list>([ MutationCategory.Custom; MutationCategory.Custom ], categories)
    Assert.Equal(1, categories |> List.distinct |> List.length)

[<Fact>]
let ``09. when a custom mutation kind is displayed, its name is used as the label`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act
    mutationKindLabel kind
    // Assert
    |> TestApp.Assert_Mutation_Label_Equal $"Custom: {Stub.CustomMutationKindName}"
    |> ignore

[<Fact>]
let ``10. when a custom mutation kind matches a definition key, lookup returns its definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act
    kind
    |> getDefinition Stub.CustomMutationDefinitions
    // Assert
    |> TestApp.Assert_Mutation_Definition_Equal Stub.CustomMutationDefinition
    |> ignore

[<Fact>]
let ``11. when a custom candidate has a matching definition key, enrichment applies its definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName
    let candidate =
        TestApp.parseSource "let flag = true"
        |> findMutationCandidates Stub.CustomFsName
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
let ``12. when a custom mutation kind has no matching definition key, lookup reports the missing definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName

    // Act & Assert
    kind
    |> TestApp.Assert_CustomMutationDefinition_Unregistered Map.empty
    |> ignore

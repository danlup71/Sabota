module Tests._005_MutationTypesConsistency

open Sabota.Types.MutationTypes
open Sabota.Types.MutationDefinitions
open Sabota.Application.Report
open Xunit
open TestApp

[<Fact>]
let ``01. all mutation kinds have a category mapping`` () =
    // Arrange
    Stub.AllMutationKinds
    |> List.map getCategory
    // Act & Assert
    |> List.iter (fun category -> Assert.Contains(category, Stub.AllMutationCategories))

[<Fact>]
let ``02. all mutation categories have at least one kind`` () =
    // Arrange 
    let coveredCategories = Stub.AllMutationKinds |> List.map getCategory |> List.distinct
    // Act & Assert
    Stub.AllMutationCategories
    |> List.iter (fun category ->
        Assert.Contains(category, coveredCategories))

[<Fact>]
let ``03. built-in categories have distinct selector variables and custom mutations share one`` () =
    // Arrange Act & Assert
    Stub.BuiltInMutationSelectorEnvironmentVariableNames
    |> TestApp.Assert_BuiltInMutationSelectorMappings "SABOTA_CUSTOM"

    [ MutationKind.Custom "custom-name"
      MutationKind.Custom "custom_name" ]
    |> TestApp.Assert_CustomMutationKinds_UseSelector MutationCategory.Custom "SABOTA_CUSTOM"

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
    Stub.AllMutationKinds
    // Act & Assert
    |> TestApp.Assert_MutationKind_Count_MatchesDefinition

[<Fact>]
let ``07. mutation category constructors include one custom category beyond built-in categories`` () =
    // Arrange
    Stub.AllMutationCategories
    // Act & Assert
    |> TestApp.Assert_MutationCategory_Count_IncludesCustomCategory

[<Fact>]
let ``08. custom mutation names map to the single custom category`` () =
    // Arrange
    [ MutationKind.Custom Stub.CustomMutationKindName
      MutationKind.Custom "AnotherCustomMutation" ]
    // Act & Assert
    |> List.map getCategory
    |> TestApp.Assert_MutationCategories_Equal [ MutationCategory.Custom; MutationCategory.Custom ]

[<Fact>]
let ``09. when a custom mutation kind is displayed, its name is used as the label`` () =
    // Arrange
    MutationKind.Custom Stub.CustomMutationKindName
    // Act
    |> mutationKindLabel 
    // Assert
    |> TestApp.Assert_Mutation_Label_Equal $"Custom: {Stub.CustomMutationKindName}"
    |> ignore

[<Fact>]
let ``10. when a custom mutation kind matches a definition key, lookup returns its definition`` () =
    // Arrange
    MutationKind.Custom Stub.CustomMutationKindName
    // Act
    |> getDefinition Stub.CustomMutationDefinitions
    // Assert
    |> TestApp.Assert_Mutation_Definition_Equal Stub.CustomMutationDefinition
    |> ignore

[<Fact>]
let ``11. when a custom candidate has a matching definition key, enrichment applies its definition`` () =
    // Arrange
    let kind = MutationKind.Custom Stub.CustomMutationKindName
    let source = "let flag = true"

    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidatesWithSource [] Map.empty Stub.AllMutationCategories Stub.CustomFsName source
    |> List.head
    |> fun candidate -> { candidate with Kind = kind }

    // Act
    |> enrich Stub.CustomMutationDefinitions
    // Assert
    |> TestApp.Assert_Enriched_Original Stub.CustomMutationDefinition.Original
    |> TestApp.Assert_Enriched_Replacement Stub.CustomMutationDefinition.Replacement
    |> TestApp.Assert_Enriched_SurvivorInterpretation Stub.CustomMutationDefinition.SurvivorInterpretation
    |> ignore

[<Fact>]
let ``12. when a custom mutation kind has no matching definition key, lookup reports the missing definition`` () =
    // Arrange
    MutationKind.Custom Stub.CustomMutationKindName

    // Act & Assert
    |> TestApp.Assert_CustomMutationDefinition_Unregistered Map.empty
    |> ignore

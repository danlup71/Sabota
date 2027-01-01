module Stub

open System.IO
open Sabota.Types.MutationTypes
open Sabota.Types.MutationDefinitions

let noCliOverrides : Sabota.Types.ArgsTypes.ParsedArgs =
    { TestProject = None
      SolutionRoot = None
      Target = None
      Categories = None
      ConfigPath = None }

/// All MutationCategory values for test consistency checks.
let AllMutationCategories : MutationCategory list =
    [ Equality
      RelationalBoundary
      RelationalReversal
      Boolean
      Arithmetic
      Conditional
      Option
      ReturnListValue
      ControlFlow ]

/// Built-in mutation categories and their selector environment-variable names.
let BuiltInMutationSelectorEnvironmentVariableNames : (MutationCategory * string) list =
    [ Equality, "SABOTA_EQUALITY"
      RelationalBoundary, "SABOTA_RELATIONAL_BOUNDARY"
      RelationalReversal, "SABOTA_RELATIONAL_REVERSAL"
      Boolean, "SABOTA_BOOLEAN"
      Arithmetic, "SABOTA_ARITHMETIC"
      Conditional, "SABOTA_CONDITIONAL"
      Option, "SABOTA_OPTION"
      ReturnListValue, "SABOTA_RETURN_LIST_VALUE"
      ControlFlow, "SABOTA_CONTROL_FLOW" ]

/// All built-in MutationKind values for test consistency checks.
let AllMutationKinds : MutationKind list =
    [ EqualityToInequality
      InequalityToEquality
      TrueToFalse
      FalseToTrue
      GreaterToGreaterOrEqual
      GreaterOrEqualToGreater
      LessToLessOrEqual
      LessOrEqualToLess
      GreaterToLess
      GreaterToLessOrEqual
      LessToGreater
      LessToGreaterOrEqual
      PlusToMinus
      MinusToPlus
      TimesToDivide
      DivideToTimes
      AndToOr
      OrToAnd
      SomeToNone
      ReturnListValueToEmpty
      ConditionToNotCondition
      NotConditionToCondition ]
    |> List.map BuiltIn

/// Name used to identify a custom mutation kind in consistency tests.
let CustomMutationKindName = "test custom mutation"

/// Definition associated with the custom mutation kind used in consistency tests.
let CustomMutationDefinition : MutationDefinition =
    { Original = "Yes"
      Replacement = "No"
      Description = "Replace Yes with No."
      SurvivorInterpretation = "The tests did not detect that Yes was replaced with No." }

/// Custom mutation definitions keyed by the custom mutation kind identifier.
let CustomMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomMutationKindName, CustomMutationDefinition ]

/// Description and lookup key used for the custom mutation in configuration tests.
let ConfiguredCustomMutationDescription = "YesToNo"

/// Description used for a disabled custom mutation in configuration tests.
let DisabledCustomMutationDescription = "NoToYes"

/// Built-in category name written in the custom mutation configuration test.
let ConfiguredCategoryName = "Equality"

/// JSON config containing a custom mutation with one invalid field value.
let customMutationConfigJson enabled field invalidValue =
    let fieldValue name defaultValue =
        let value = if field = name then invalidValue else defaultValue
        if isNull value then "null"
        else System.Text.Json.JsonSerializer.Serialize(value)

    sprintf """{"testProject":"test.fsproj","solutionRoot":".","timeout":60,"categories":{"Equality":true},"customMutations":[{"enabled":%b,"original":%s,"replacement":%s,"description":%s,"survivorInterpretation":%s}]}"""
        enabled
        (fieldValue "original" "Yes")
        (fieldValue "replacement" "No")
        (fieldValue "description" "Replace Yes with No")
        (fieldValue "survivorInterpretation" "The tests did not detect the replacement.")

/// Original text used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationOriginal = "Yes"

/// Replacement text used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationReplacement = "No"

/// Survivor interpretation used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationSurvivorInterpretation = "The tests did not detect that a successful Yes became an No."

/// Definition loaded from configuration in custom mutation tests.
let ConfiguredCustomMutationDefinition : MutationDefinition =
    { Original = ConfiguredCustomMutationOriginal
      Replacement = ConfiguredCustomMutationReplacement
      Description = ConfiguredCustomMutationDescription
      SurvivorInterpretation = ConfiguredCustomMutationSurvivorInterpretation }

/// Configured custom mutation definitions keyed by their descriptions.
let ConfiguredCustomMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ ConfiguredCustomMutationDescription, ConfiguredCustomMutationDefinition ]

/// F# source used to verify custom mutation discovery and application.
let ConfiguredCustomMutationSource =
    $"type ConfiguredResult = | {ConfiguredCustomMutationOriginal} | {ConfiguredCustomMutationReplacement}\nlet response = {ConfiguredCustomMutationOriginal}"

/// Expected source after applying the configured DU case mutation.
let ConfiguredCustomMutationExpectedSource =
    $"type ConfiguredResult = | {ConfiguredCustomMutationOriginal} | {ConfiguredCustomMutationReplacement}\nlet response = {ConfiguredCustomMutationReplacement}"

/// Name used for a custom mutation targeting a same-payload union case.
let CustomUnionCaseMutationName = "CustomPresentToAbsent"

/// Definition used to verify custom mutations resolve union cases as syntax expressions.
let CustomUnionCaseMutationDefinition : MutationDefinition =
    { Original = "Present"
      Replacement = "Absent"
      Description = "Replace one payload-bearing union case with another."
      SurvivorInterpretation = "The tests did not detect that the payload-bearing union case changed." }

/// Custom union case mutation keyed by its configured name.
let CustomUnionCaseMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomUnionCaseMutationName, CustomUnionCaseMutationDefinition ]

/// Comment occurrence that must not be discovered as a custom mutation.
let CustomUnionCaseComment = "// Present appears in this comment"

/// String literal occurrence that must not be discovered as a custom mutation.
let CustomUnionCaseStringLiteral = "let text = \"Present\""

/// Union case application that should be replaced by the custom mutation.
let CustomUnionCaseOriginalApplication = "type UserChoice = | Present of int | Absent of int\nlet value : UserChoice = Present 42"

/// Union case application after the custom mutation is applied.
let CustomUnionCaseExpectedMutation = "type UserChoice = | Present of int | Absent of int\nlet value : UserChoice = Absent 42"

/// Name used for replacing a payload-less case declared in the same union.
let CustomNoOpUnionMutationName = "NoOpToAfterProfileVerifiedResult"

/// Original case declared in the same-union declaration regression fixture.
let CustomNoOpUnionOriginalCaseName = "NoOp"

/// Replacement case declared before the original case in the regression fixture.
let CustomNoOpUnionReplacementCaseName = "AfterProfileVerifiedResult"

/// First executable binding used by the DU declaration exclusion fixture.
let CustomNoOpUnionFirstBindingName = "first"

/// Second executable binding used by the DU declaration exclusion fixture.
let CustomNoOpUnionSecondBindingName = "second"

/// Definition for replacing the payload-less fallback case at a use site.
let CustomNoOpUnionMutationDefinition : MutationDefinition =
    { Original = CustomNoOpUnionOriginalCaseName
      Replacement = CustomNoOpUnionReplacementCaseName
      Description = "Replace the fallback identification event."
      SurvivorInterpretation = "The tests did not detect that the fallback identification event changed." }

/// Custom mutation definitions for the DU declaration exclusion regression test.
let CustomNoOpUnionMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomNoOpUnionMutationName, CustomNoOpUnionMutationDefinition ]

/// Source containing the matching union case declaration and an executable use site.
let CustomNoOpUnionSource =
    $"type IdentificationEvent = | {CustomNoOpUnionReplacementCaseName} | {CustomNoOpUnionOriginalCaseName}\nlet {CustomNoOpUnionFirstBindingName} = Ok {CustomNoOpUnionOriginalCaseName}\nlet {CustomNoOpUnionSecondBindingName} = Ok {CustomNoOpUnionOriginalCaseName}"

/// Expected source after changing both executable use sites, not the DU declaration.
let CustomNoOpUnionExpectedSource =
    $"type IdentificationEvent = | {CustomNoOpUnionReplacementCaseName} | {CustomNoOpUnionOriginalCaseName}\nlet {CustomNoOpUnionFirstBindingName} = Ok {CustomNoOpUnionReplacementCaseName}\nlet {CustomNoOpUnionSecondBindingName} = Ok {CustomNoOpUnionReplacementCaseName}"

/// Union type declaring the original case in the cross-union mutation fixture.
let CustomCrossUnionOriginalTypeName = "PersonalDataEvent"

/// Union type declaring the replacement case in the cross-union mutation fixture.
let CustomCrossUnionReplacementTypeName = "IdentificationEvent"

/// Binding name used by the cross-union mutation fixture.
let CustomCrossUnionBindingName = "personalDataEvent"

/// Source file containing the original case from a different union than its configured replacement.
let CustomCrossUnionSource =
    $"type {CustomCrossUnionOriginalTypeName} = | {CustomNoOpUnionOriginalCaseName}\nlet {CustomCrossUnionBindingName} = {CustomNoOpUnionOriginalCaseName}"

/// File name where the incompatible replacement case is declared.
let CustomCrossUnionReplacementFileName = "Identification.fs"

/// Separate source file declaring the incompatible replacement case.
let CustomCrossUnionReplacementSource =
    $"type {CustomCrossUnionReplacementTypeName} = | {CustomNoOpUnionReplacementCaseName}"

/// Name used for a custom mutation between union cases that carry the same payload.
let CustomPayloadUnionMutationName = "CustomPayloadSuccessToAlternative"

/// Union type name used by the custom payload-preservation fixture.
let CustomPayloadUnionTypeName = "PayloadResult"

/// Original union case carrying a string payload in the preservation fixture.
let CustomPayloadUnionOriginalCaseName = "PayloadSuccess"

/// Replacement union case carrying the same string payload in the preservation fixture.
let CustomPayloadUnionReplacementCaseName = "PayloadAlternative"

/// Payload expression that must survive a custom union-case replacement.
let CustomPayloadUnionValue = "payload"

/// Value binding used by the custom payload-preservation fixture.
let CustomPayloadUnionBindingName = "result"

/// Definition for replacing one string-payload union case with another.
let CustomPayloadUnionMutationDefinition : MutationDefinition =
    { Original = CustomPayloadUnionOriginalCaseName
      Replacement = CustomPayloadUnionReplacementCaseName
      Description = "Replace one payload result case with another."
      SurvivorInterpretation = "The tests did not detect that the payload result case changed." }

/// Custom mutation definitions for the payload-preservation regression test.
let CustomPayloadUnionMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomPayloadUnionMutationName, CustomPayloadUnionMutationDefinition ]

/// Source where a custom payload-bearing case is replaced by another case with the same payload.
let CustomPayloadUnionSource =
    $"type {CustomPayloadUnionTypeName} = | {CustomPayloadUnionOriginalCaseName} of string | {CustomPayloadUnionReplacementCaseName} of string\nlet {CustomPayloadUnionBindingName} : {CustomPayloadUnionTypeName} = {CustomPayloadUnionOriginalCaseName} \"{CustomPayloadUnionValue}\""

/// Expected source after replacing the case while preserving its payload expression.
let CustomPayloadUnionExpectedSource =
    $"type {CustomPayloadUnionTypeName} = | {CustomPayloadUnionOriginalCaseName} of string | {CustomPayloadUnionReplacementCaseName} of string\nlet {CustomPayloadUnionBindingName} : {CustomPayloadUnionTypeName} = {CustomPayloadUnionReplacementCaseName} \"{CustomPayloadUnionValue}\""

/// Generated mutation name for replacing a case whose declaration is in another source file.
let CustomExternalPayloadUnionMutationName = "LoginVerificationResultToRecoverPasswordVerificationResult"

/// File containing the union declaration for the cross-file payload-preservation fixture.
let CustomExternalPayloadUnionDeclarationFileName = "external-union.fs"

/// Original case name used by the cross-file payload-preservation fixture.
let CustomExternalPayloadUnionOriginalCaseName = "LoginVerificationResult"

/// Replacement case name used by the cross-file payload-preservation fixture.
let CustomExternalPayloadUnionReplacementCaseName = "RecoverPasswordVerificationResult"

/// Value names carried by the cross-file payload-preservation fixture.
let CustomExternalPayloadUnionValueNames = [ "ev"; "session" ]

/// Generated custom mutation definition for replacing a case declared outside the current file.
let CustomExternalPayloadUnionMutationDefinition : MutationDefinition =
    { Original = CustomExternalPayloadUnionOriginalCaseName
      Replacement = CustomExternalPayloadUnionReplacementCaseName
      Description = "Replace the login verification result case."
      SurvivorInterpretation = "The tests did not detect that the login verification result case changed." }

/// Custom mutations for the cross-file payload-preservation regression test.
let CustomExternalPayloadUnionMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomExternalPayloadUnionMutationName, CustomExternalPayloadUnionMutationDefinition ]

/// Use-site source for a case declared elsewhere, with a second value in the outer tuple.
let CustomExternalPayloadUnionSource =
    $"let result = Ok ({CustomExternalPayloadUnionOriginalCaseName} {List.head CustomExternalPayloadUnionValueNames}, {List.last CustomExternalPayloadUnionValueNames})"

/// Union declaration kept in a separate file for the cross-file payload-preservation fixture.
let CustomExternalPayloadUnionDeclarationSource =
    $"type LoginVerification = | {CustomExternalPayloadUnionOriginalCaseName} of string | {CustomExternalPayloadUnionReplacementCaseName} of string"

/// Expected source after replacing only the case constructor and retaining all payload values.
let CustomExternalPayloadUnionExpectedSource =
    $"let result = Ok ({CustomExternalPayloadUnionReplacementCaseName} {List.head CustomExternalPayloadUnionValueNames}, {List.last CustomExternalPayloadUnionValueNames})"

/// F# source containing a union case in code, a comment, and a string literal.
let CustomUnionCaseSource =
    String.concat "\n"
        [ CustomUnionCaseComment
          CustomUnionCaseStringLiteral
          CustomUnionCaseOriginalApplication ]

/// Name used to identify a custom mutation for a DU case that collides with a method name.
let CustomUnionCaseMethodCollisionMutationName = "CustomVerifyEmailToNoOp"

/// DU case name that intentionally collides with a method name in the mutation-discovery fixture.
let CustomUnionCaseMethodCollisionCaseName = "VerifyEmail"

/// Module name containing the same-named method in the mutation-discovery fixture.
let CustomUnionCaseMethodCollisionModuleName = "UserRepo"

/// Union type name containing the colliding DU case in the mutation-discovery fixture.
let CustomUnionCaseMethodCollisionTypeName = "VerificationResult"

/// Replacement DU case name used by the same-named method regression test.
let CustomUnionCaseMethodCollisionReplacementCaseName = "NoOp"

/// Parameter name used by the same-named method regression test.
let CustomUnionCaseMethodCollisionParameterName = "token"

/// Method-result binding name used by the same-named method regression test.
let CustomUnionCaseMethodCollisionMethodResultName = "methodResult"

/// DU-result binding name used by the same-named method regression test.
let CustomUnionCaseMethodCollisionUnionResultName = "unionResult"

/// Custom mutation definition used to verify only the DU case is selected when a method has the same name.
let CustomUnionCaseMethodCollisionMutationDefinition : MutationDefinition =
    { Original = CustomUnionCaseMethodCollisionCaseName
      Replacement = CustomUnionCaseMethodCollisionReplacementCaseName
      Description = "Replace the verification case with no operation."
      SurvivorInterpretation = "The tests did not detect that the verification case was replaced." }

/// Custom mutation definitions for the DU case and same-named method regression test.
let CustomUnionCaseMethodCollisionMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomUnionCaseMethodCollisionMutationName, CustomUnionCaseMethodCollisionMutationDefinition ]

/// F# source containing a DU case and a qualified method with the same final identifier.
let CustomUnionCaseMethodCollisionSource =
    $"module {CustomUnionCaseMethodCollisionModuleName} =\n    let {CustomUnionCaseMethodCollisionCaseName} {CustomUnionCaseMethodCollisionParameterName} = {CustomUnionCaseMethodCollisionParameterName}\ntype {CustomUnionCaseMethodCollisionTypeName} = | {CustomUnionCaseMethodCollisionCaseName} | {CustomUnionCaseMethodCollisionReplacementCaseName}\nlet {CustomUnionCaseMethodCollisionMethodResultName} = {CustomUnionCaseMethodCollisionModuleName}.{CustomUnionCaseMethodCollisionCaseName} \"{CustomUnionCaseMethodCollisionParameterName}\"\nlet {CustomUnionCaseMethodCollisionUnionResultName} : {CustomUnionCaseMethodCollisionTypeName} = {CustomUnionCaseMethodCollisionCaseName}"

/// Expected source after mutating the DU case without replacing the same-named method call.
let CustomUnionCaseMethodCollisionExpectedSource =
    $"module {CustomUnionCaseMethodCollisionModuleName} =\n    let {CustomUnionCaseMethodCollisionCaseName} {CustomUnionCaseMethodCollisionParameterName} = {CustomUnionCaseMethodCollisionParameterName}\ntype {CustomUnionCaseMethodCollisionTypeName} = | {CustomUnionCaseMethodCollisionCaseName} | {CustomUnionCaseMethodCollisionReplacementCaseName}\nlet {CustomUnionCaseMethodCollisionMethodResultName} = {CustomUnionCaseMethodCollisionModuleName}.{CustomUnionCaseMethodCollisionCaseName} \"{CustomUnionCaseMethodCollisionParameterName}\"\nlet {CustomUnionCaseMethodCollisionUnionResultName} : {CustomUnionCaseMethodCollisionTypeName} = {CustomUnionCaseMethodCollisionReplacementCaseName}"

/// Default test project file name used in validate tests.
let TestProjectName = "test.fsproj"

/// Default solution root directory name used in validate tests.
let SolutionRootName = "solution"

/// Default F# source file name used in validate tests.
let FileFsName = "file.fs"

/// C# source file name used in validate tests for wrong-extension scenarios.
let FileCsName = "file.cs"

/// First F# source file name used in multi-file validate tests.
let File1FsName = "file1.fs"

/// Second F# source file name used in multi-file validate tests.
let File2FsName = "file2.fs"

/// Non-existent file name used in validate tests.
let NonExistentFsName = "nonexistent.fs"

/// Source directory name used in validate tests.
let DirSrcName = "src"

/// Nested source directory name used when testing recursive init discovery.
let InitNestedDirectoryName = "nested"

/// Excluded build directory name used when testing init discovery.
let InitExcludedBuildDirectoryName = "bin"

/// Discriminated-union type name used when testing init discovery.
let InitDiscoveredUnionTypeName = "InitResult"

/// First discriminated-union case name used when testing init discovery.
let InitDiscoveredUnionSuccessCase = "InitSuccess"

/// Second discriminated-union case name with a matching payload used when testing init discovery.
let InitDiscoveredUnionAlternativeSuccessCase = "InitAlternativeSuccess"

/// Discriminated-union case name with a different payload used when testing init discovery.
let InitDiscoveredUnionNumericCase = "InitNumeric"

/// Discriminated-union case name used when testing init discovery.
let InitDiscoveredUnionFailureCase = "InitFailure"

/// Third discriminated-union case name used to verify all directional replacements are generated.
let InitDiscoveredUnionPendingCase = "InitPending"

/// F# source used to verify init discovers declared union cases but ignores comments and strings.
let InitDiscoveredUnionSource =
    $"type {InitDiscoveredUnionTypeName} = | {InitDiscoveredUnionSuccessCase} of string | {InitDiscoveredUnionAlternativeSuccessCase} of string | {InitDiscoveredUnionNumericCase} of int | {InitDiscoveredUnionFailureCase} | {InitDiscoveredUnionPendingCase}\n// type Ignored = | CommentCase\nlet text = \"type Ignored = | StringCase\""

/// First union type used to verify duplicate case labels are qualified in generated mutations.
let InitDuplicateCaseFirstTypeName = "FirstResult"

/// Second union type used to verify duplicate case labels are qualified in generated mutations.
let InitDuplicateCaseSecondTypeName = "SecondResult"

/// Case label shared by two different union types in the init collision fixture.
let InitDuplicateCaseSharedName = "Shared"

/// First union's unique alternative case label in the init collision fixture.
let InitDuplicateCaseFirstAlternativeName = "FirstReady"

/// Second union's unique alternative case label in the init collision fixture.
let InitDuplicateCaseSecondAlternativeName = "SecondReady"

/// Value name bound to an instance of the first union in the duplicate-case fixture.
let InitDuplicateCaseFirstValueName = "firstResult"

/// Value name bound to an instance of the second union in the duplicate-case fixture.
let InitDuplicateCaseSecondValueName = "secondResult"

/// F# source with the same case label declared in two different union types.
let InitDuplicateCaseUnionSource =
    $"type {InitDuplicateCaseFirstTypeName} = | {InitDuplicateCaseSharedName} | {InitDuplicateCaseFirstAlternativeName}\ntype {InitDuplicateCaseSecondTypeName} = | {InitDuplicateCaseSharedName} | {InitDuplicateCaseSecondAlternativeName}"

/// Namespace containing same-named unions for scope-aware init discovery tests.
let InitScopedUnionNamespaceName = "ScopeFixture"

/// First nested module containing a same-named union in the scope-aware fixture.
let InitScopedUnionFirstModuleName = "First"

/// Second nested module containing a same-named union in the scope-aware fixture.
let InitScopedUnionSecondModuleName = "Second"

/// Union type name shared by the nested modules in the scope-aware fixture.
let InitScopedUnionTypeName = "Result"

/// First case label shared by the nested unions in the scope-aware fixture.
let InitScopedUnionSharedCaseName = "Shared"

/// Second case label shared by the nested unions in the scope-aware fixture.
let InitScopedUnionReadyCaseName = "Ready"

/// Qualified scope of the first nested union in the scope-aware fixture.
let InitScopedUnionFirstScopeName = $"{InitScopedUnionNamespaceName}.{InitScopedUnionFirstModuleName}"

/// Qualified scope of the second nested union in the scope-aware fixture.
let InitScopedUnionSecondScopeName = $"{InitScopedUnionNamespaceName}.{InitScopedUnionSecondModuleName}"

/// Fully qualified type name of the first nested union in the scope-aware fixture.
let InitScopedUnionFirstTypeName = $"{InitScopedUnionFirstScopeName}.{InitScopedUnionTypeName}"

/// Fully qualified type name of the second nested union in the scope-aware fixture.
let InitScopedUnionSecondTypeName = $"{InitScopedUnionSecondScopeName}.{InitScopedUnionTypeName}"

/// Source containing same-named unions and fully qualified references in separate modules.
let InitScopedUnionSource =
    String.concat "\n"
        [ $"namespace {InitScopedUnionNamespaceName}"
          $"module {InitScopedUnionFirstModuleName} ="
          $"    type {InitScopedUnionTypeName} = | {InitScopedUnionSharedCaseName} | {InitScopedUnionReadyCaseName}"
          $"    let firstValue = {InitScopedUnionFirstTypeName}.{InitScopedUnionSharedCaseName}"
          $"module {InitScopedUnionSecondModuleName} ="
          $"    type {InitScopedUnionTypeName} = | {InitScopedUnionSharedCaseName} | {InitScopedUnionReadyCaseName}"
          $"    let secondValue = {InitScopedUnionSecondTypeName}.{InitScopedUnionSharedCaseName}" ]

/// Union cases expected from scope-aware init discovery.
let InitScopedUnionCases =
    [ { ScopeName = InitScopedUnionFirstScopeName
        UnionTypeName = InitScopedUnionFirstTypeName
        Name = $"{InitScopedUnionFirstTypeName}.{InitScopedUnionSharedCaseName}"
        Original = InitScopedUnionSharedCaseName
        PayloadTypes = None }
      { ScopeName = InitScopedUnionFirstScopeName
        UnionTypeName = InitScopedUnionFirstTypeName
        Name = $"{InitScopedUnionFirstTypeName}.{InitScopedUnionReadyCaseName}"
        Original = InitScopedUnionReadyCaseName
        PayloadTypes = None }
      { ScopeName = InitScopedUnionSecondScopeName
        UnionTypeName = InitScopedUnionSecondTypeName
        Name = $"{InitScopedUnionSecondTypeName}.{InitScopedUnionSharedCaseName}"
        Original = InitScopedUnionSharedCaseName
        PayloadTypes = None }
      { ScopeName = InitScopedUnionSecondScopeName
        UnionTypeName = InitScopedUnionSecondTypeName
        Name = $"{InitScopedUnionSecondTypeName}.{InitScopedUnionReadyCaseName}"
        Original = InitScopedUnionReadyCaseName
        PayloadTypes = None } ]

/// Generated mutation values expected for unions with identical names in separate modules.
let InitScopedUnionMutations =
    [ (false, $"{InitScopedUnionFirstTypeName}.{InitScopedUnionSharedCaseName}", $"{InitScopedUnionFirstTypeName}.{InitScopedUnionReadyCaseName}", $"{InitScopedUnionSharedCaseName}To{InitScopedUnionReadyCaseName}", $"The tests did not detect that a successful {InitScopedUnionSharedCaseName} became an {InitScopedUnionReadyCaseName}.")
      (false, $"{InitScopedUnionFirstTypeName}.{InitScopedUnionReadyCaseName}", $"{InitScopedUnionFirstTypeName}.{InitScopedUnionSharedCaseName}", $"{InitScopedUnionReadyCaseName}To{InitScopedUnionSharedCaseName}", $"The tests did not detect that a successful {InitScopedUnionReadyCaseName} became an {InitScopedUnionSharedCaseName}.")
      (false, $"{InitScopedUnionSecondTypeName}.{InitScopedUnionSharedCaseName}", $"{InitScopedUnionSecondTypeName}.{InitScopedUnionReadyCaseName}", $"{InitScopedUnionSharedCaseName}To{InitScopedUnionReadyCaseName}_1", $"The tests did not detect that a successful {InitScopedUnionSharedCaseName} became an {InitScopedUnionReadyCaseName}.")
      (false, $"{InitScopedUnionSecondTypeName}.{InitScopedUnionReadyCaseName}", $"{InitScopedUnionSecondTypeName}.{InitScopedUnionSharedCaseName}", $"{InitScopedUnionReadyCaseName}To{InitScopedUnionSharedCaseName}_1", $"The tests did not detect that a successful {InitScopedUnionReadyCaseName} became an {InitScopedUnionSharedCaseName}.") ]

/// Explicit top-level module name used to verify module-scope discovery.
let InitNamedModuleName = "NamedScope"

/// Source declaring a union inside an explicitly named top-level module.
let InitNamedModuleSource =
    String.concat "\n"
        [ $"module {InitNamedModuleName}"
          $"type {InitScopedUnionTypeName} = | {InitScopedUnionSharedCaseName} | {InitScopedUnionReadyCaseName}" ]

/// Union cases expected from the explicitly named top-level module fixture.
let InitNamedModuleCases =
    [ { ScopeName = InitNamedModuleName
        UnionTypeName = $"{InitNamedModuleName}.{InitScopedUnionTypeName}"
        Name = $"{InitNamedModuleName}.{InitScopedUnionTypeName}.{InitScopedUnionSharedCaseName}"
        Original = InitScopedUnionSharedCaseName
        PayloadTypes = None }
      { ScopeName = InitNamedModuleName
        UnionTypeName = $"{InitNamedModuleName}.{InitScopedUnionTypeName}"
        Name = $"{InitNamedModuleName}.{InitScopedUnionTypeName}.{InitScopedUnionReadyCaseName}"
        Original = InitScopedUnionReadyCaseName
        PayloadTypes = None } ]

/// Generated mutation name for replacing the shared case in the second scoped union.
let CustomScopedUnionMutationName = $"{InitScopedUnionSharedCaseName}To{InitScopedUnionReadyCaseName}_1"

/// Definition for the second scoped union mutation regression test.
let CustomScopedUnionMutationDefinition : MutationDefinition =
    { Original = $"{InitScopedUnionSecondTypeName}.{InitScopedUnionSharedCaseName}"
      Replacement = $"{InitScopedUnionSecondTypeName}.{InitScopedUnionReadyCaseName}"
      Description = CustomScopedUnionMutationName
      SurvivorInterpretation = "The tests did not detect that the second scoped result changed." }

/// Custom mutation definitions for the second scoped union regression test.
let CustomScopedUnionMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomScopedUnionMutationName, CustomScopedUnionMutationDefinition ]

/// Expected source after mutating only the second module's case with a relative qualifier.
let CustomScopedUnionExpectedSource =
    InitScopedUnionSource.Replace(
        $"{InitScopedUnionSecondTypeName}.{InitScopedUnionSharedCaseName}",
        $"{InitScopedUnionTypeName}.{InitScopedUnionReadyCaseName}")

/// Union cases expected from the duplicate-case init fixture.
let InitDuplicateCaseUnionCases =
    [ { ScopeName = ""
        UnionTypeName = InitDuplicateCaseFirstTypeName
        Name = $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseSharedName}"
        Original = InitDuplicateCaseSharedName
        PayloadTypes = None }
      { ScopeName = ""
        UnionTypeName = InitDuplicateCaseFirstTypeName
        Name = $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseFirstAlternativeName}"
        Original = InitDuplicateCaseFirstAlternativeName
        PayloadTypes = None }
      { ScopeName = ""
        UnionTypeName = InitDuplicateCaseSecondTypeName
        Name = $"{InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSharedName}"
        Original = InitDuplicateCaseSharedName
        PayloadTypes = None }
      { ScopeName = ""
        UnionTypeName = InitDuplicateCaseSecondTypeName
        Name = $"{InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSecondAlternativeName}"
        Original = InitDuplicateCaseSecondAlternativeName
        PayloadTypes = None } ]

/// Expected init mutations with the shared case qualified to its declaring union.
let InitDuplicateCaseUnionMutations =
    [ (false, $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseSharedName}", InitDuplicateCaseFirstAlternativeName, $"{InitDuplicateCaseSharedName}To{InitDuplicateCaseFirstAlternativeName}", $"The tests did not detect that a successful {InitDuplicateCaseSharedName} became an {InitDuplicateCaseFirstAlternativeName}.")
      (false, InitDuplicateCaseFirstAlternativeName, $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseSharedName}", $"{InitDuplicateCaseFirstAlternativeName}To{InitDuplicateCaseSharedName}", $"The tests did not detect that a successful {InitDuplicateCaseFirstAlternativeName} became an {InitDuplicateCaseSharedName}.")
      (false, $"{InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSharedName}", InitDuplicateCaseSecondAlternativeName, $"{InitDuplicateCaseSharedName}To{InitDuplicateCaseSecondAlternativeName}", $"The tests did not detect that a successful {InitDuplicateCaseSharedName} became an {InitDuplicateCaseSecondAlternativeName}.")
      (false, InitDuplicateCaseSecondAlternativeName, $"{InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSharedName}", $"{InitDuplicateCaseSecondAlternativeName}To{InitDuplicateCaseSharedName}", $"The tests did not detect that a successful {InitDuplicateCaseSecondAlternativeName} became an {InitDuplicateCaseSharedName}.") ]

/// Name used to identify a custom mutation targeting a case label shared by two union types.
let CustomDuplicateUnionCaseMutationName = "CustomFirstResultSharedToFirstReady"

/// Custom mutation definition targeting the shared case in the first union type.
let CustomDuplicateUnionCaseMutationDefinition : MutationDefinition =
    { Original = $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseSharedName}"
      Replacement = InitDuplicateCaseFirstAlternativeName
      Description = "Replace the first result's shared case with its ready case."
      SurvivorInterpretation = "The tests did not detect that the first result's shared case was replaced." }

/// Custom mutation definitions for the duplicate union-case name regression test.
let CustomDuplicateUnionCaseMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomDuplicateUnionCaseMutationName, CustomDuplicateUnionCaseMutationDefinition ]

/// F# source using the same case label in two types with an explicit type qualifier at each use.
let CustomDuplicateUnionCaseSource =
    $"type {InitDuplicateCaseFirstTypeName} = | {InitDuplicateCaseSharedName} | {InitDuplicateCaseFirstAlternativeName}\ntype {InitDuplicateCaseSecondTypeName} = | {InitDuplicateCaseSharedName} | {InitDuplicateCaseSecondAlternativeName}\nlet {InitDuplicateCaseFirstValueName} : {InitDuplicateCaseFirstTypeName} = {InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseSharedName}\nlet {InitDuplicateCaseSecondValueName} : {InitDuplicateCaseSecondTypeName} = {InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSharedName}"

/// Expected source after only the first union's shared case is replaced.
let CustomDuplicateUnionCaseExpectedSource =
    $"type {InitDuplicateCaseFirstTypeName} = | {InitDuplicateCaseSharedName} | {InitDuplicateCaseFirstAlternativeName}\ntype {InitDuplicateCaseSecondTypeName} = | {InitDuplicateCaseSharedName} | {InitDuplicateCaseSecondAlternativeName}\nlet {InitDuplicateCaseFirstValueName} : {InitDuplicateCaseFirstTypeName} = {InitDuplicateCaseFirstAlternativeName}\nlet {InitDuplicateCaseSecondValueName} : {InitDuplicateCaseSecondTypeName} = {InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSharedName}"

/// Discriminated-union cases expected from the init discovery source.
let InitDiscoveredUnionCases =
    [ { ScopeName = ""
        UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionSuccessCase}"
        Original = InitDiscoveredUnionSuccessCase
        PayloadTypes = Some [ "string" ] }
      { ScopeName = ""
        UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionAlternativeSuccessCase}"
        Original = InitDiscoveredUnionAlternativeSuccessCase
        PayloadTypes = Some [ "string" ] }
      { ScopeName = ""
        UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionNumericCase}"
        Original = InitDiscoveredUnionNumericCase
        PayloadTypes = Some [ "int" ] }
      { ScopeName = ""
        UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionFailureCase}"
        Original = InitDiscoveredUnionFailureCase
        PayloadTypes = None }
      { ScopeName = ""
        UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionPendingCase}"
        Original = InitDiscoveredUnionPendingCase
        PayloadTypes = None } ]

/// Mutation description generated when the success case is replaced by the failure case.
let InitSuccessToFailureDescription = $"{InitDiscoveredUnionSuccessCase}To{InitDiscoveredUnionFailureCase}"

/// Mutation description generated when the success case is replaced by the matching-payload success case.
let InitSuccessToAlternativeSuccessDescription = $"{InitDiscoveredUnionSuccessCase}To{InitDiscoveredUnionAlternativeSuccessCase}"

/// Mutation description generated when the matching-payload success case is replaced by the success case.
let InitAlternativeSuccessToSuccessDescription = $"{InitDiscoveredUnionAlternativeSuccessCase}To{InitDiscoveredUnionSuccessCase}"

/// Mutation description generated when the failure case is replaced by the success case.
let InitFailureToSuccessDescription = $"{InitDiscoveredUnionFailureCase}To{InitDiscoveredUnionSuccessCase}"

/// Mutation description generated when the success case is replaced by the pending case.
let InitSuccessToPendingDescription = $"{InitDiscoveredUnionSuccessCase}To{InitDiscoveredUnionPendingCase}"

/// Mutation description generated when the failure case is replaced by the pending case.
let InitFailureToPendingDescription = $"{InitDiscoveredUnionFailureCase}To{InitDiscoveredUnionPendingCase}"

/// Mutation description generated when the pending case is replaced by the success case.
let InitPendingToSuccessDescription = $"{InitDiscoveredUnionPendingCase}To{InitDiscoveredUnionSuccessCase}"

/// Mutation description generated when the pending case is replaced by the failure case.
let InitPendingToFailureDescription = $"{InitDiscoveredUnionPendingCase}To{InitDiscoveredUnionFailureCase}"

/// Expected directional mutations generated from the discovered union cases.
let InitDiscoveredUnionMutations =
    [ (false, InitDiscoveredUnionSuccessCase, InitDiscoveredUnionAlternativeSuccessCase, InitSuccessToAlternativeSuccessDescription, $"The tests did not detect that a successful {InitDiscoveredUnionSuccessCase} became an {InitDiscoveredUnionAlternativeSuccessCase}.")
      (false, InitDiscoveredUnionAlternativeSuccessCase, InitDiscoveredUnionSuccessCase, InitAlternativeSuccessToSuccessDescription, $"The tests did not detect that a successful {InitDiscoveredUnionAlternativeSuccessCase} became an {InitDiscoveredUnionSuccessCase}.")
      (false, InitDiscoveredUnionFailureCase, InitDiscoveredUnionPendingCase, InitFailureToPendingDescription, $"The tests did not detect that a successful {InitDiscoveredUnionFailureCase} became an {InitDiscoveredUnionPendingCase}.")
      (false, InitDiscoveredUnionPendingCase, InitDiscoveredUnionFailureCase, InitPendingToFailureDescription, $"The tests did not detect that a successful {InitDiscoveredUnionPendingCase} became an {InitDiscoveredUnionFailureCase}.") ]

/// Existing custom mutation original value used to verify parameterized replacement and parameterless preservation.
let InitExistingCustomMutationOriginal = "KeepMe"

/// Existing custom mutation replacement used to verify parameterized replacement and parameterless preservation.
let InitExistingCustomMutationReplacement = "Preserved"

/// Existing custom mutation description collides with a discovered mutation to verify replacement.
let InitExistingCustomMutationDescription = InitSuccessToAlternativeSuccessDescription

/// Existing custom mutation survivor interpretation used to verify parameterless preservation.
let InitExistingCustomMutationSurvivorInterpretation = "Existing interpretation"

/// Existing config test-project path used to verify unrelated settings are preserved.
let InitExistingConfigTestProject = "ExistingTestProject.fsproj"

/// Existing solution-root path used to verify init preserves unrelated settings.
let InitExistingConfigSolutionRoot = "ExistingSolution"

/// Existing file target used to verify init preserves unrelated settings.
let InitExistingConfigFile = "ExistingFile.fs"

/// Existing directory target used to verify init preserves unrelated settings.
let InitExistingConfigDirectory = "ExistingDirectory"

/// Existing unknown config property used to verify init preserves future settings.
let InitExistingConfigFutureSetting = "PreserveMe"

/// Existing config fixture with a configured custom mutation used to verify init replacement and preservation behavior.
let InitExistingConfigJson =
    $"""{{"testProject":"{InitExistingConfigTestProject}","solutionRoot":"{InitExistingConfigSolutionRoot}","file":"{InitExistingConfigFile}","directory":"{InitExistingConfigDirectory}","categories":{{"Option":false}},"futureSetting":"{InitExistingConfigFutureSetting}","customMutations":[{{"enabled":true,"original":"{InitExistingCustomMutationOriginal}","replacement":"{InitExistingCustomMutationReplacement}","description":"{InitExistingCustomMutationDescription}","survivorInterpretation":"{InitExistingCustomMutationSurvivorInterpretation}"}}]}}"""

/// First directory name used in multi-directory validate tests.
let Dir1Name = "dir1"

/// Second directory name used in multi-directory validate tests.
let Dir2Name = "dir2"

/// Non-existent directory name used in validate tests.
let NonExistentDirName = "no_dir"

/// Test file name used in independent mutation tests.
let TestFsName = "test.fs"

/// Source fixture containing equality comparisons and unrelated Boolean values for selector tests.
let EqualitySelectorsSource =
    "let left x = x\n"
    + "let right y = y\n"
    + "let areEqual x y = (left x = right y)\n"
    + "let areNotEqual x y =\n    (left x\n     <>\n     right y)\n"
    + "let isEnabled = true\n"
    + "let isDisabled = false\n"

/// Source fixture containing nested conditional expressions and observable short-circuiting.
let NestedConditionalSelectorsSource =
    "let nested left middle right = left && (middle || right)\n"
    + "let mutable evaluations = 0\n"
    + "let mark value = evaluations <- evaluations + 1; value\n"
    + "let shortCircuit left = left && (false || mark true)\n"
    + "let evaluationCount () = evaluations\n"

/// First source file name used to verify runtime selector assignment across files.
let RuntimeSelectorFirstFileName = "first.fs"

/// First source file used to verify runtime selector assignment across files.
let RuntimeSelectorFirstSource = "let first = true\nlet second = false"

/// Second source file name used to verify runtime selector assignment across files.
let RuntimeSelectorSecondFileName = "second.fs"

/// Second source file used to verify runtime selector assignment across files.
let RuntimeSelectorSecondSource = "let third = true"

/// Expected first runtime selector output in the runtime selector test.
let RuntimeSelectorFirstOutput = "GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"1\" then (false) else (true)"

/// Expected second runtime selector output in the runtime selector test.
let RuntimeSelectorSecondOutput = "GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"2\" then (true) else (false)"

/// Expected third runtime selector output in the runtime selector test.
let RuntimeSelectorThirdOutput = "GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"3\" then (false) else (true)"

/// Expected preview text for the first source in the runtime selector test.
let RuntimeSelectorFirstPreview = "let first = true"

/// Source fixture containing a function application with a list argument.
let ListArgumentSource = """
    module TestModule
    let part = returnCollection [0]
    """

/// Source fixture containing a multiline list and an indexed access.
let MultilineListWithIndexedAccessSource = """
    module TestModule
    let returnCollection = [
        "item1"
        "item2"
    ]
    let part = Some returnCollection[0]
    """

/// Source fixture containing nested and disjoint mutation sites.
let NestedDisjointSitesSource = "  aa+bb+cc  dd+ee  "

/// Expected source after rewriting the nested and disjoint mutation sites.
let NestedDisjointSitesRewrittenSource =
    "  (if System.Environment.GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"1\" then (mutated-1) else (aa+(if System.Environment.GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"2\" then (mutated-2) else (bb))+cc))  (if System.Environment.GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"3\" then (mutated-3) else (dd+ee))  "

/// Source directory used in copy tests.
let TestSourceDirectory = Path.Combine(Path.GetTempPath(), "Sabota", "Projects", "Sample1")

/// Project file content used in copy tests.
let TestProjectContent = "<Project/>"

/// Work folder used in copy tests.
let TestWorkFolder = Path.Combine(Path.GetTempPath(), "Sabota", "run-123")

/// Source directory name used in recursive-copy tests.
let CopyTestSourceDirectoryName = "source"

/// Target directory name used in recursive-copy tests.
let CopyTestTargetDirectoryName = "target"

/// First source file name used in multi-file mutation tests.
let SourceFile1Name = "file1.fs"

/// Second source file name used in multi-file mutation tests.
let SourceFile2Name = "file2.fs"

/// Custom file name used in enrich metadata tests.
let CustomFsName = "custom.fs"

/// Source file path used in custom mutation batch tests.
let CustomMutationBatchSourceFile = Path.Combine(TestSourceDirectory, "custom.fs")

/// Source containing three custom mutation sites, with the third site separated from the first two.
let CustomRecoveryThreeMutationSitesSource =
    String.concat System.Environment.NewLine
        ([ "module Use"; ""; "open Product"; ""; "let first = Alpha"; "let second = Beta" ]
         @ List.replicate 40 ""
         @ [ "let third = Gamma" ])

/// Source containing five custom mutation sites on the same DU.
let CustomRecoverySeparateSitesSameDUSource =
    String.concat System.Environment.NewLine
        [ "module Use"
          ""
          "open Product"
          ""
          "let first = Alpha"
          "let second = Beta"
          "let third = Gamma"
          "let fourth = Delta"
          "let fifth = Epsilon" ]

/// Union type name assigned to each candidate in the separate-sites recovery test.
let CustomRecoverySeparateSitesSameDUUnionTypeName (candidateId: int) =
    match candidateId with
    | 1
    | 2
    | 3 -> "Product.FailingChoice"
    | 4 -> "Product.UnrelatedChoice"
    | _ -> "Product.AnotherUnrelatedChoice"

/// Shape of a custom mutation definition used to build recovery test candidates.
type CustomMutationCandidateStub =
    { Name: string
      Original: string
      Replacement: string }

/// Source containing four custom mutation sites, with two candidates sharing a DU.
let CustomRecoverySeparateSitesSharedDUSource =
    String.concat System.Environment.NewLine
        [ "module Use"
          ""
          "open Product"
          ""
          "let first = Alpha"
          "let second = Beta"
          "let third = Gamma"
          "let fourth = Delta" ]

/// Custom mutation definitions for the separate sites in the shared-DU recovery test.
let CustomRecoverySeparateSitesSharedDUCandidateDefinitions : CustomMutationCandidateStub list =
    [ { Name = "AlphaToMissing"; Original = "Alpha"; Replacement = "MissingAlpha" }
      { Name = "BetaToMissing"; Original = "Beta"; Replacement = "MissingBeta" }
      { Name = "GammaToDelta"; Original = "Gamma"; Replacement = "Delta" }
      { Name = "DeltaToMissing"; Original = "Delta"; Replacement = "MissingDelta" } ]

/// Source containing three match sites and one standalone value.
let CustomRecoveryMatchSitesAndStandaloneValueSource =
    String.concat System.Environment.NewLine
        [ "module Use"
          ""
          "let first value = match value with | Alpha -> 1"
          "let second value = match value with | Beta -> 2"
          "let third value = match value with | Gamma -> 3"
          "let unrelated value = Delta" ]

/// Config file name used in config loading tests.
let ConfigFileName = "sabota.json"

/// Base directory used for virtual config-loading test paths.
let ConfigTestBaseDirectory = Path.Combine(Path.GetTempPath(), "Sabota", "Projects", "ConfigTest")

/// Placeholder test-project path generated in a new config file.
let ConfigTestProjectPlaceholder = "Path_To_UnitTest.fsproj"

/// Placeholder solution-root path generated in a new config file.
let ConfigSolutionRootPlaceholder = "Path_To_Solution_Folder"

/// Non-existent config file name used to verify missing-config errors.
let NonExistentConfigFileName = "nonexistent.json"

/// Test timeout in seconds included in generated config fixtures unless overridden.
let DefaultTestTimeoutSeconds = 60

/// Explicit test timeout in seconds used by configuration loading tests.
let ConfiguredTestTimeoutSeconds = 17

/// Short process timeout in seconds used to verify timed process termination.
let ShortTestTimeoutSeconds = 1

/// Build output directory used in test-runner configuration fixtures.
let TestBuildOutputDirectoryName = "obj"

/// NuGet assets file used in test-runner configuration fixtures.
let TestProjectAssetsFileName = "project.assets.json"

/// SDK and test-runner configuration file name.
let GlobalJsonFileName = "global.json"

/// Invalid project file name used by the build-failure test.
let InvalidTestProjectName = "Invalid.fsproj"

/// Report output directory used to isolate report-generation tests.
let ReportTestOutputDirectoryName = "reports"

/// Config subdirectory name used in config path resolution tests.
let ConfigSubDirName = "config"

/// Resources directory name used in config path resolution tests (relative path target).
let ResourcesDirName = "resources"

/// UnitTest subdirectory name used in config path resolution tests.
let UnitTestDirName = "UnitTest"

/// Custom config file name used in -config flag tests.
let CustomConfigFileName = "custom_config.json"

/// Config JSON with required paths but no timeout, used to verify timeout validation.
let ConfigDtoMissingTimeoutJson = $"""{{"testProject":"{TestProjectName}","solutionRoot":"{SolutionRootName}","categories":{{}},"customMutations":[]}}"""

/// Config JSON with required values but without parallelization settings, used to verify their defaults.
let ConfigDtoMissingParallelizationJson = $"""{{"testProject":"{TestProjectName}","solutionRoot":"{SolutionRootName}","timeout":{DefaultTestTimeoutSeconds},"categories":{{}},"customMutations":[]}}"""

/// Config JSON with an invalid timeout and empty sections used to verify timeout validation errors.
let ConfigDtoInvalidTimeoutJson = """{"timeout":"invalid","categories":{},"customMutations":[]}"""

/// Config JSON containing a custom mutation field with the wrong type to verify deserialization fails.
let ConfigDtoMalformedMutationsJson =
    """{"categories":{},"customMutations":[null,{"enabled":true,"original":7,"replacement":"No","description":"broken","survivorInterpretation":"broken"}]}"""

/// Config JSON with a non-boolean category value used to verify strict deserialization.
let ConfigDtoInvalidCategoriesJson = """{"categories":{"Arithmetic":"banana"}}"""

/// Config JSON with required values but no categories object.
let ConfigDtoMissingCategoriesJson = $"""{{"testProject":"{TestProjectName}","solutionRoot":"{SolutionRootName}","timeout":{DefaultTestTimeoutSeconds},"customMutations":[]}}"""

/// Malformed config JSON with a trailing comma on line three, used to verify line reporting.
let ConfigMalformedJson =
    """{
  "testProject": "sample",
}"""

/// Path containing a null character, used to verify path-resolution errors are separate from missing requirements.
let InvalidPathName = "invalid\u0000path"




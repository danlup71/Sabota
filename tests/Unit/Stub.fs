module Stub

open Sabota.MutationTypes
open Sabota.MuationDefinitions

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
let ConfiguredCustomMutationSource = $"let response = {ConfiguredCustomMutationOriginal}"

/// Name used for a custom mutation targeting an option union case.
let CustomUnionCaseMutationName = "CustomSomeToNone"

/// Definition used to verify custom mutations resolve union cases as syntax expressions.
let CustomUnionCaseMutationDefinition : MutationDefinition =
    { Original = "Some"
      Replacement = "None"
      Description = "Replace an option value with no value."
      SurvivorInterpretation = "The tests did not detect that the option value was removed." }

/// Custom union case mutation keyed by its configured name.
let CustomUnionCaseMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ CustomUnionCaseMutationName, CustomUnionCaseMutationDefinition ]

/// Comment occurrence that must not be discovered as a custom mutation.
let CustomUnionCaseComment = "// Some appears in this comment"

/// String literal occurrence that must not be discovered as a custom mutation.
let CustomUnionCaseStringLiteral = "let text = \"Some\""

/// Union case application that should be replaced by the custom mutation.
let CustomUnionCaseOriginalApplication = "let value : int option = Some 42"

/// Union case application after the custom mutation is applied.
let CustomUnionCaseExpectedMutation = "let value : int option = None"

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

/// Union cases expected from the duplicate-case init fixture.
let InitDuplicateCaseUnionCases =
    [ { UnionTypeName = InitDuplicateCaseFirstTypeName
        Name = $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseSharedName}"
        Original = InitDuplicateCaseSharedName
        PayloadTypes = None }
      { UnionTypeName = InitDuplicateCaseFirstTypeName
        Name = $"{InitDuplicateCaseFirstTypeName}.{InitDuplicateCaseFirstAlternativeName}"
        Original = InitDuplicateCaseFirstAlternativeName
        PayloadTypes = None }
      { UnionTypeName = InitDuplicateCaseSecondTypeName
        Name = $"{InitDuplicateCaseSecondTypeName}.{InitDuplicateCaseSharedName}"
        Original = InitDuplicateCaseSharedName
        PayloadTypes = None }
      { UnionTypeName = InitDuplicateCaseSecondTypeName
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
    [ { UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionSuccessCase}"
        Original = InitDiscoveredUnionSuccessCase
        PayloadTypes = Some [ "string" ] }
      { UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionAlternativeSuccessCase}"
        Original = InitDiscoveredUnionAlternativeSuccessCase
        PayloadTypes = Some [ "string" ] }
      { UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionNumericCase}"
        Original = InitDiscoveredUnionNumericCase
        PayloadTypes = Some [ "int" ] }
      { UnionTypeName = InitDiscoveredUnionTypeName
        Name = $"{InitDiscoveredUnionTypeName}.{InitDiscoveredUnionFailureCase}"
        Original = InitDiscoveredUnionFailureCase
        PayloadTypes = None }
      { UnionTypeName = InitDiscoveredUnionTypeName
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

/// First source file name used in multi-file mutation tests.
let SourceFile1Name = "file1.fs"

/// Second source file name used in multi-file mutation tests.
let SourceFile2Name = "file2.fs"

/// Custom file name used in enrich metadata tests.
let CustomFsName = "custom.fs"

/// Set of excluded build directory names used in excluded directory tests.
let ExcludedBuildDirs = Set.ofList ["debug"; "release"; "bin"; "obj"]

/// Config file name used in config loading tests.
let ConfigFileName = "sabota.json"

/// Default test timeout in seconds used when configuration omits the timeout value.
let DefaultTestTimeoutSeconds = 60

/// Explicit test timeout in seconds used by configuration loading tests.
let ConfiguredTestTimeoutSeconds = 17

/// Short process timeout in seconds used to verify timed process termination.
let ShortTestTimeoutSeconds = 1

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




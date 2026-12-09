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

/// Name used for a custom mutation configured in the enabled mutation tests.
let ConfiguredCustomMutationName = "YesToNo"

/// Built-in category name written in the custom mutation configuration test.
let ConfiguredCategoryName = "Equality"

/// Name used for a disabled custom mutation in configuration tests.
let DisabledCustomMutationName = "NoToYes"

/// Original text used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationOriginal = "Yes"

/// Replacement text used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationReplacement = "No"

/// Description used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationDescription = "Replace Yes with No."

/// Survivor interpretation used by the enabled custom mutation in configuration tests.
let ConfiguredCustomMutationSurvivorInterpretation = "The tests did not detect that Yes was replaced with No."

/// Definition loaded from configuration in custom mutation tests.
let ConfiguredCustomMutationDefinition : MutationDefinition =
    { Original = ConfiguredCustomMutationOriginal
      Replacement = ConfiguredCustomMutationReplacement
      Description = ConfiguredCustomMutationDescription
      SurvivorInterpretation = ConfiguredCustomMutationSurvivorInterpretation }

/// Configured custom mutation definitions keyed by their configuration names.
let ConfiguredCustomMutationDefinitions : Map<string, MutationDefinition> =
    Map.ofList [ ConfiguredCustomMutationName, ConfiguredCustomMutationDefinition ]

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

/// F# source containing a union case in code, a comment, and a string literal.
let CustomUnionCaseSource =
    String.concat "\n"
        [ CustomUnionCaseComment
          CustomUnionCaseStringLiteral
          CustomUnionCaseOriginalApplication ]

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

/// Config subdirectory name used in config path resolution tests.
let ConfigSubDirName = "config"

/// Resources directory name used in config path resolution tests (relative path target).
let ResourcesDirName = "resources"

/// UnitTest subdirectory name used in config path resolution tests.
let UnitTestDirName = "UnitTest"

/// Custom config file name used in -config flag tests.
let CustomConfigFileName = "custom_config.json"




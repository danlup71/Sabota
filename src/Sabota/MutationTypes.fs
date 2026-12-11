module Sabota.MutationTypes

open System

let defaultTestTimeoutSeconds = 60

type MutationCategory =
    | Equality
    | RelationalBoundary
    | RelationalReversal
    | Boolean
    | Arithmetic
    | Conditional
    | Option
    | ReturnListValue
    | ControlFlow
    | Custom of string

type BuiltInMutation =

    // -------------------- Equality
    | EqualityToInequality
    | InequalityToEquality
    
    // -------------------- Boolean
    | TrueToFalse
    | FalseToTrue
    
    // -------------------- RelationalBoundary
    | GreaterToGreaterOrEqual
    | GreaterOrEqualToGreater
    | LessToLessOrEqual
    | LessOrEqualToLess    

    // -------------------- RelationalReversal
    | GreaterToLess
    | GreaterToLessOrEqual
    | LessToGreater
    | LessToGreaterOrEqual


    // -------------------- Arithmetic
    | PlusToMinus
    | MinusToPlus
    | TimesToDivide
    | DivideToTimes

    // -------------------- Conditional
    | AndToOr
    | OrToAnd
    
    // -------------------- Option
    | SomeToNone
   
    // -------------------- ReturnValue
    | ReturnListValueToEmpty

    // -------------------- ControlFlow
    | ConditionToNotCondition
    | NotConditionToCondition


type MutationKind =
     | BuiltIn of BuiltInMutation
     | Custom of string
    
    
let private getBuiltInCategory = function
    | EqualityToInequality
    | InequalityToEquality ->
        Equality

    | TrueToFalse
    | FalseToTrue ->
        Boolean

    | GreaterToGreaterOrEqual
    | GreaterOrEqualToGreater
    | LessToLessOrEqual
    | LessOrEqualToLess ->
        RelationalBoundary

    | GreaterToLess
    | GreaterToLessOrEqual
    | LessToGreater
    | LessToGreaterOrEqual ->
        RelationalReversal

    | PlusToMinus
    | MinusToPlus
    | TimesToDivide
    | DivideToTimes ->
        Arithmetic

    | AndToOr
    | OrToAnd ->
        Conditional

    | SomeToNone ->
        Option

    | ReturnListValueToEmpty ->
        ReturnListValue

    | ConditionToNotCondition
    | NotConditionToCondition ->
        ControlFlow

let getCategory = function
    | BuiltIn kind -> getBuiltInCategory kind
    | MutationKind.Custom name -> MutationCategory.Custom name

type MutationStatus =
| Killed
| Survived
| BuildFailed
| TimedOut
    
type MutationOutcome =
    {
        Status: MutationStatus
        Interpretation: string
    }

type MutationResult =
    {
        MutationId: int
        MutationType: MutationKind
        File: string
        Range: FSharp.Compiler.Text.Range
        Original: string
        Mutated: string
        Outcome: MutationOutcome
        PreviewOriginal: string
        PreviewMutated: string
        Link: string
    }

type FileTarget =
    | Files of string list
    | Directories of string list
    static member Empty() : FileTarget = Files []

type MutationDefinition =
    {
        Original : string
        Replacement : string
        Description : string
        SurvivorInterpretation : string
    }

type DiscoveredUnionCase =
    {
        ScopeName : string
        UnionTypeName : string
        Name : string
        Original : string
        PayloadTypes : string list option
    }

type ConfigDefaults =
    {
        TestProject : string
        SolutionRoot : string
        TimeoutSeconds : int
        File : string option
        Directory : string option
        Categories : MutationCategory list
        CustomMutations : Map<string, MutationDefinition>
    }
    static member Default =
        {
            TestProject = ""
            SolutionRoot = ""
            TimeoutSeconds = defaultTestTimeoutSeconds
            File = None
            Directory = None
            Categories = List.Empty
            CustomMutations = Map.empty
        }
    
type Workspace =
    { Folder : string
      SolutionDir : string
      TestProject : string
      Config: ConfigDefaults
      Target: FileTarget
      TestProjectArtifactsCache : string option
      SolutionArtifactsCache : string option
    }
    
type RunResult =
    {
        runResult: MutationResult list
        executionTime: TimeSpan
    }

type FileMutationSummary =
    {
        File: string
        MutationCount: int
    }

type CategoryMutationSummary =
    {
        Category: MutationCategory
        Count: int
    }

type MutationDiscoverySummary =
    {
        TotalFiles: int
        TotalMutations: int
        Files: FileMutationSummary list
        Categories: CategoryMutationSummary list
    }
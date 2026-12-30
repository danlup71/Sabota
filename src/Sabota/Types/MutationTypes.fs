module Sabota.Types.MutationTypes

open Sabota.Types.AliasTypes

let defaultTestTimeoutSeconds = 60
let defaultParallelization = true
let defaultParallelCores = 2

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
    | Custom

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
    | MutationKind.Custom _ -> MutationCategory.Custom

let getMutationSelectorEnvironmentVariableName (category: MutationCategory) =
    match category with
    | Equality -> "SABOTA_EQUALITY"
    | RelationalBoundary -> "SABOTA_RELATIONAL_BOUNDARY"
    | RelationalReversal -> "SABOTA_RELATIONAL_REVERSAL"
    | Boolean -> "SABOTA_BOOLEAN"
    | Arithmetic -> "SABOTA_ARITHMETIC"
    | Conditional -> "SABOTA_CONDITIONAL"
    | Option -> "SABOTA_OPTION"
    | ReturnListValue -> "SABOTA_RETURN_LIST_VALUE"
    | ControlFlow -> "SABOTA_CONTROL_FLOW"
    | MutationCategory.Custom -> "SABOTA_CUSTOM"


type FileTarget =
    | Files of FileSystemPath list
    | Directories of FileSystemPath list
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
        TestProject : FileSystemPath
        SolutionRoot : FileSystemPath
        TimeoutSeconds : int
        Parallelization : bool
        Cores : int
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
            Parallelization = defaultParallelization
            Cores = defaultParallelCores
            File = None
            Directory = None
            Categories = List.Empty
            CustomMutations = Map.empty
        }
    
    

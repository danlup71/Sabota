module Sabota.MuationDefinitions

open Sabota.MutationCandidates
open Sabota.MutationTypes

type MutationDefinition = Sabota.MutationTypes.MutationDefinition

let private getBuiltInDefinition = function
    | MutationTypes.BuiltInMutation.EqualityToInequality ->
        { Original = "="
          Replacement = "<>"
          Description = "Equality replaced with inequality."
          SurvivorInterpretation = "The tests did not detect that an equality check was inverted." }

    | MutationTypes.BuiltInMutation.InequalityToEquality ->
        { Original = "<>"
          Replacement = "="
          Description = "Inequality replaced with equality."
          SurvivorInterpretation = "The tests did not detect that an inequality check was inverted." }

    | MutationTypes.BuiltInMutation.TrueToFalse ->
        { Original = "true"
          Replacement = "false"
          Description = "Boolean true replaced with false."
          SurvivorInterpretation = "The tests did not detect that a true literal was changed to false." }

    | MutationTypes.BuiltInMutation.FalseToTrue ->
        { Original = "false"
          Replacement = "true"
          Description = "Boolean false replaced with true."
          SurvivorInterpretation = "The tests did not detect that a false literal was changed to true." }
        
    | MutationTypes.BuiltInMutation.GreaterToGreaterOrEqual -> 
        { Original = ">"
          Replacement = ">="
          Description = "Greater-than replaced with greater-than-or-equal."
          SurvivorInterpretation = "The tests did not detect that a strict greater-than comparison was relaxed to include equality." }
        
    | MutationTypes.BuiltInMutation.GreaterOrEqualToGreater -> 
        { Original = ">="
          Replacement = ">"
          Description = "Greater-than-or-equal replaced with greater-than."
          SurvivorInterpretation = "The tests did not detect that an inclusive greater-than-or-equal comparison was made strict." }
        
    | MutationTypes.BuiltInMutation.LessToLessOrEqual -> 
        { Original = "<"
          Replacement = "<="
          Description = "Less-than replaced with less-than-or-equal."
          SurvivorInterpretation = "The tests did not detect that a strict less-than comparison was relaxed to include equality." }
        
    | MutationTypes.BuiltInMutation.LessOrEqualToLess -> 
        { Original = "<="
          Replacement = "<"
          Description = "Less-than-or-equal replaced with less-than."
          SurvivorInterpretation = "The tests did not detect that an inclusive less-than-or-equal comparison was made strict." }

    | MutationTypes.BuiltInMutation.GreaterToLess -> 
        { Original = ">"
          Replacement = "<"
          Description = "Greater-than replaced with less-than."
          SurvivorInterpretation = "The tests did not detect that a greater-than comparison was reversed to less-than." }

    | MutationTypes.BuiltInMutation.GreaterToLessOrEqual -> 
        { Original = ">"
          Replacement = "<="
          Description = "Greater-than replaced with less-than-or-equal."
          SurvivorInterpretation = "The tests did not detect that a greater-than comparison was reversed to less-than-or-equal." }

    | MutationTypes.BuiltInMutation.LessToGreater -> 
        { Original = "<"
          Replacement = ">"
          Description = "Less-than replaced with greater-than."
          SurvivorInterpretation = "The tests did not detect that a less-than comparison was reversed to greater-than." }

    | MutationTypes.BuiltInMutation.LessToGreaterOrEqual -> 
        { Original = "<"
          Replacement = ">="
          Description = "Less-than replaced with greater-than-or-equal."
          SurvivorInterpretation = "The tests did not detect that a less-than comparison was reversed to greater-than-or-equal." }

    | MutationTypes.BuiltInMutation.PlusToMinus -> 
        { Original = "+"
          Replacement = "-"
          Description = "Addition replaced with subtraction."
          SurvivorInterpretation = "The tests did not detect that an addition operation was changed to subtraction." }

    | MutationTypes.BuiltInMutation.MinusToPlus -> 
        { Original = "-"
          Replacement = "+"
          Description = "Subtraction replaced with addition."
          SurvivorInterpretation = "The tests did not detect that a subtraction operation was changed to addition." }

    | MutationTypes.BuiltInMutation.TimesToDivide -> 
        { Original = "*"
          Replacement = "/"
          Description = "Multiplication replaced with division."
          SurvivorInterpretation = "The tests did not detect that a multiplication operation was changed to division." }

    | MutationTypes.BuiltInMutation.DivideToTimes -> 
        { Original = "/"
          Replacement = "*"
          Description = "Division replaced with multiplication."
          SurvivorInterpretation = "The tests did not detect that a division operation was changed to multiplication." }

    | MutationTypes.BuiltInMutation.AndToOr -> 
        { Original = "&&"
          Replacement = "||"
          Description = "Logical AND replaced with logical OR."
          SurvivorInterpretation = "The tests did not detect that a logical AND was changed to logical OR." }

    | MutationTypes.BuiltInMutation.OrToAnd -> 
        { Original = "||"
          Replacement = "&&"
          Description = "Logical OR replaced with logical AND."
          SurvivorInterpretation = "The tests did not detect that a logical OR was changed to logical AND." }

    | MutationTypes.BuiltInMutation.SomeToNone -> 
        { Original = "Some"
          Replacement = "None"
          Description = "Some value replaced with None."
          SurvivorInterpretation = "The tests did not detect that a Some value was changed to None." }

    | MutationTypes.BuiltInMutation.ReturnListValueToEmpty -> 
        { Original = "[...]"
          Replacement = "[]"
          Description = "List expression replaced with empty list."
          SurvivorInterpretation = "The tests did not detect that a list return value was changed to an empty list." }

    | MutationTypes.BuiltInMutation.ConditionToNotCondition -> 
        { Original = "if condition then"
          Replacement = "if not condition then"
          Description = "If condition negated with 'not'."
          SurvivorInterpretation = "The tests did not detect that an if condition was negated." }

    | MutationTypes.BuiltInMutation.NotConditionToCondition -> 
        { Original = "if not condition then"
          Replacement = "if condition then"
          Description = "Negated if condition removed 'not'."
          SurvivorInterpretation = "The tests did not detect that a negated if condition had its negation removed." }

let getDefinition (customDefinitions: Map<string, MutationDefinition>) kind =
    match kind with
    | MutationTypes.BuiltIn builtInKind -> getBuiltInDefinition builtInKind
    | MutationTypes.MutationKind.Custom customKind ->
        match Map.tryFind customKind customDefinitions with
        | Some definition -> definition
        | None -> invalidArg (nameof kind) $"Custom mutation kind '{customKind}' does not have a registered definition."

let enrich (customDefinitions: Map<string, MutationDefinition>) (candidate:MutationCandidate) =
    let definition =
        getDefinition customDefinitions candidate.Kind

    let replacement =
        if candidate.Replacement = "" then definition.Replacement
        else candidate.Replacement

    { candidate with Replacement = replacement; Original = definition.Original; SurvivorInterpretation = definition.SurvivorInterpretation }

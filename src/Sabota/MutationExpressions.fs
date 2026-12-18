module Sabota.MutationExpressions

open System
open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.MutatorTypes
open Sabota.Types.AliasTypes

let internal createConditionRemovingNot (text: CodeFragment) =
    let condition = text.Trim()
    if not (condition.StartsWith("not", StringComparison.Ordinal)) then
        invalidArg (nameof text) "ControlFlow source does not start with 'not'."

    let argument = condition.Substring(3)
    if String.IsNullOrWhiteSpace argument then
        invalidArg (nameof text) "ControlFlow source has no condition after 'not'."

    if argument.Length > 0 && not (Char.IsWhiteSpace argument[0] || argument[0] = '(') then
        invalidArg (nameof text) "ControlFlow source has no separator after 'not'."

    let argument = argument.TrimStart()
    if argument.StartsWith("(") && argument.EndsWith(")") then
        argument.Substring(1, argument.Length - 2).Trim()
    else
        argument

let private arithmeticFunctionReplacement = function
    | BuiltIn PlusToMinus -> "op_Subtraction"
    | BuiltIn MinusToPlus -> "op_Addition"
    | BuiltIn TimesToDivide -> "op_Division"
    | BuiltIn DivideToTimes -> "op_Multiply"
    | kind -> invalidArg (nameof kind) $"Mutation kind '{kind}' is not an Arithmetic operator mutation."

let private conditionalFunctionReplacement = function
    | BuiltIn AndToOr -> "op_BooleanOr"
    | BuiltIn OrToAnd -> "op_BooleanAnd"
    | kind -> invalidArg (nameof kind) $"Mutation kind '{kind}' is not a Conditional operator mutation."

let internal arithmeticOperatorReplacement (batchFile: SourceFileWithMutationCandidates) (candidate: Mutation) (originalOperator: Operator) =
    if originalOperator.Trim() = candidate.Original then
        candidate.Replacement
    else
        let functionName = arithmeticFunctionReplacement candidate.Kind
        let separator = originalOperator.LastIndexOf('.')
        let qualifiedPrefix =
            if separator < 0 then ""
            else originalOperator.Substring(0, separator + 1)
        let originalFunctionName = originalOperator.Substring(separator + 1)
        if not (originalFunctionName.StartsWith("op_", StringComparison.Ordinal)) then
            invalidArg (nameof batchFile) $"Arithmetic mutation {candidate.Id} in '{batchFile.File}' does not select an operator token or operator function."
        let replacementPrefix =
            if qualifiedPrefix = "LanguagePrimitives." then "Operators."
            else qualifiedPrefix
        replacementPrefix + functionName

let internal conditionalOperatorReplacement (batchFile: SourceFileWithMutationCandidates) (candidate: Mutation) (originalOperator: Operator) =
    if originalOperator.Trim() = candidate.Original then
        candidate.Replacement
    else
        let functionName = conditionalFunctionReplacement candidate.Kind
        let separator = originalOperator.LastIndexOf('.')
        let qualifiedPrefix =
            if separator < 0 then ""
            else originalOperator.Substring(0, separator + 1)
        let originalFunctionName = originalOperator.Substring(separator + 1)
        if not (originalFunctionName.StartsWith("op_", StringComparison.Ordinal)) then
            invalidArg (nameof batchFile) $"Conditional mutation {candidate.Id} in '{batchFile.File}' does not select an operator token or operator function."
        let replacementPrefix =
            if qualifiedPrefix = "LanguagePrimitives." then "Operators."
            else qualifiedPrefix
        replacementPrefix + functionName

let internal completeExpressionReplacement (categoryName: string) (batchFile: SourceFileWithMutationCandidates) (candidate:
        Mutation) (_: string) =
    if String.IsNullOrWhiteSpace candidate.Replacement then
        invalidArg (nameof batchFile) $"{categoryName} mutation {candidate.Id} in '{batchFile.File}' has an empty replacement."

    candidate.Replacement

let internal controlFlowConditionReplacement (batchFile: SourceFileWithMutationCandidates) (candidate: Mutation) (conditionSource: string) =
    let condition = conditionSource.Trim()
    if String.IsNullOrWhiteSpace condition then
        invalidArg (nameof batchFile) $"ControlFlow mutation {candidate.Id} in '{batchFile.File}' has an empty condition."

    match candidate.Kind with
    | BuiltIn ConditionToNotCondition -> $"not ({condition})"
    | BuiltIn NotConditionToCondition -> createConditionRemovingNot condition
    | _ -> invalidArg (nameof batchFile) $"ControlFlow mutation {candidate.Id} in '{batchFile.File}' has an unsupported mutation kind."
module Sabota.Mutator

open System
open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.DiagnosticTypes
open Sabota.MutatorTypes
open Sabota.Types.AliasTypes

let private sourceOffset (source: string) (line: int) (column: int) : int =
    let lines = source.Split('\n')
    if line < 1 || line > lines.Length then
        invalidArg (nameof line) $"Mutation range line {line} is outside the source file."

    let lineIndex = line - 1
    let lineText = lines[lineIndex]
    let contentLength = if lineText.EndsWith('\r') then lineText.Length - 1 else lineText.Length
    if column < 0 || column > contentLength then
        invalidArg (nameof column) $"Mutation range column {column} is outside source line {line}."

    let precedingLineLength =
        lines
        |> Array.take lineIndex
        |> Array.sumBy (fun text -> text.Length + 1)

    precedingLineLength + column

// Arithmetic, Conditional, Option, ReturnListValue, and ControlFlow mutations use this path.
// Their sites can be nested, but overlapping ranges must be nested or are rejected.
let private locateNestedSiteMutationsForRewrite
    (categoryName: string)
    (batchFile: SourceFileWithMutationCandidates)
    : MutationWithRewriteRange list =
    let locatedCandidates =
        batchFile.Candidates
        |> List.map (fun indexedCandidate ->
            let candidate = indexedCandidate.Candidate
            let mutationSiteRange =
                candidate.MutationSiteRange
                |> Option.defaultWith (fun () ->
                    match getCategory candidate.Kind with
                    | Option
                    | ReturnListValue
                    | ControlFlow -> candidate.Range
                    | _ -> invalidArg (nameof batchFile) $"{categoryName} mutation {candidate.Id} in '{batchFile.File}' has no mutation site range.")
            let startOffset = sourceOffset batchFile.Source mutationSiteRange.StartLine mutationSiteRange.StartColumn
            let endOffset = sourceOffset batchFile.Source mutationSiteRange.EndLine mutationSiteRange.EndColumn

            if endOffset <= startOffset then
                invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' has an empty or reversed mutation site range."

            { CandidateWithActivationId = indexedCandidate
              MutationSiteRange = mutationSiteRange
              StartOffset = startOffset
              EndOffset = endOffset })

    locatedCandidates

// TODO danlup: Each group currently contains one mutation and repeats its offsets.
// Consider using located mutations directly; nested sites still require range containment handling.
let private groupNestedSiteMutationRanges
    (locatedCandidates: MutationWithRewriteRange list)
    : MutationWithRewriteRangeGroup list =
    locatedCandidates
    |> List.map (fun located ->
        { StartOffset = located.StartOffset
          EndOffset = located.EndOffset
          Candidates = [ located ] })
    |> List.sortBy (fun group -> group.StartOffset, group.EndOffset)

let private strictlyContainsNestedSiteGroup
    (container: MutationWithRewriteRangeGroup)
    (contained: MutationWithRewriteRangeGroup)
    =
    container.StartOffset <= contained.StartOffset
    && contained.EndOffset <= container.EndOffset
    && (container.StartOffset < contained.StartOffset || contained.EndOffset < container.EndOffset)

let rec private tryFindFirstUnsupportedNestedSiteOverlap
    (remainingGroups: MutationWithRewriteRangeGroup list)
    : (MutationWithRewriteRangeGroup * MutationWithRewriteRangeGroup) option =
    match remainingGroups with
    | first :: laterGroups ->
        let conflictingGroup =
            laterGroups
            |> List.tryFind (fun second ->
                first.EndOffset > second.StartOffset
                && not (strictlyContainsNestedSiteGroup first second || strictlyContainsNestedSiteGroup second first))

        match conflictingGroup with
        | Some second -> Some (first, second)
        | None -> tryFindFirstUnsupportedNestedSiteOverlap laterGroups
    | [] -> None

let private validateNestedSiteGroups
    (categoryName: string)
    (batchFile: SourceFileWithMutationCandidates)
    (groups: MutationWithRewriteRangeGroup list)
    : unit =
    let unsupportedOverlap = tryFindFirstUnsupportedNestedSiteOverlap groups

    match unsupportedOverlap with
    | Some (first, second) ->
        let candidateId (group: MutationWithRewriteRangeGroup) = group.Candidates.Head.CandidateWithActivationId.Candidate.Id
        invalidArg (nameof batchFile) $"{categoryName} mutation ranges {candidateId first} and {candidateId second} overlap without nesting in '{batchFile.File}'."
    | None -> ()

let private findImmediateNestedSiteGroups
    (groups: MutationWithRewriteRangeGroup list)
    (parent: MutationWithRewriteRangeGroup)
    : MutationWithRewriteRangeGroup list =
    let containedGroups = groups |> List.filter (strictlyContainsNestedSiteGroup parent)
    containedGroups
    |> List.filter (fun child ->
        not (containedGroups |> List.exists (fun intermediate -> strictlyContainsNestedSiteGroup intermediate child)))

let private findRootNestedSiteGroups
    (groups: MutationWithRewriteRangeGroup list)
    : MutationWithRewriteRangeGroup list =
    groups
    |> List.filter (fun group ->
        not (groups |> List.exists (fun possibleParent -> strictlyContainsNestedSiteGroup possibleParent group)))

let private applyMutationRewrites (source: string) (rewrites: MutationRewrite list) : string =
    rewrites
    |> List.sortByDescending (fun edit -> edit.StartOffset)
    |> List.fold (fun (current: string) (edit: MutationRewrite) ->
        current.Substring(0, edit.StartOffset)
        + edit.ReplacementText
        + current.Substring(edit.EndOffset)) source

let private createMutationSelectionExpression
    (selectorEnvironmentVariable: string)
    (source: string)
    (mutationSiteStartColumn: int)
    (originalExpression: string)
    (mutatedExpressions: MutatedExpressionWithActivationId list)
    : string =
    if originalExpression.Contains('\n') then
        let newline = if source.Contains("\r\n", StringComparison.Ordinal) then "\r\n" else "\n"
        let conditionalIndent = String(' ', mutationSiteStartColumn + 1)
        let branchIndent = String(' ', mutationSiteStartColumn + 4)
        let indentBranch (expression: string) =
            let lines = expression.Replace("\r\n", "\n").Split('\n')
            lines
            |> Array.mapi (fun index line ->
                let branchLine = if index = 0 then "(" + line else line
                let branchLine = if index = lines.Length - 1 then branchLine + ")" else branchLine
                branchIndent + branchLine)
            |> String.concat newline

        let rec buildConditional (expressions: MutatedExpressionWithActivationId list) =
            match expressions with
            | [] -> indentBranch originalExpression
            | mutatedExpressionWithActivationId :: remaining ->
                let fallback =
                    match remaining with
                    | [] -> $"else{newline}{indentBranch originalExpression}"
                    | _ -> "else " + buildConditional remaining
                $"if System.Environment.GetEnvironmentVariable(\"{selectorEnvironmentVariable}\") = \"{mutatedExpressionWithActivationId.ActivationId}\" then{newline}{indentBranch mutatedExpressionWithActivationId.MutatedExpression}{newline}{conditionalIndent}{fallback}"

        "(" + buildConditional mutatedExpressions + ")"
    else
        let rec buildConditional (expressions: MutatedExpressionWithActivationId list) =
            match expressions with
            | [] -> $"({originalExpression})"
            | mutatedExpressionWithActivationId :: remaining ->
                $"if System.Environment.GetEnvironmentVariable(\"{selectorEnvironmentVariable}\") = \"{mutatedExpressionWithActivationId.ActivationId}\" then ({mutatedExpressionWithActivationId.MutatedExpression}) else {buildConditional remaining}"

        "(" + buildConditional mutatedExpressions + ")"

let rec private createNestedSiteRewrite
    (categoryName: string)
    (selectorEnvironmentVariable: string)
    (candidateReplacement: SourceFileWithMutationCandidates -> Mutation -> string -> string)
    (batchFile: SourceFileWithMutationCandidates)
    (groups: MutationWithRewriteRangeGroup list)
    (group: MutationWithRewriteRangeGroup)
    : MutationRewrite =
    let first = group.Candidates.Head
    let originalSource = batchFile.Source.Substring(group.StartOffset, group.EndOffset - group.StartOffset)
    let children =
        findImmediateNestedSiteGroups groups group
        |> List.map (fun child ->
            { StartOffset = child.StartOffset - group.StartOffset
              EndOffset = child.EndOffset - group.StartOffset
              CandidateIds = child.Candidates |> List.map (fun located -> located.CandidateWithActivationId.Candidate.Id)
              CandidateExpressions = []
              CandidateLocationRanges = []
              ReplacementText = (createNestedSiteRewrite categoryName selectorEnvironmentVariable candidateReplacement batchFile groups child).ReplacementText })

    let originalExpression = applyMutationRewrites originalSource children |> fun expression -> expression.Trim()
    if String.IsNullOrWhiteSpace originalExpression then
        invalidArg (nameof batchFile) $"{categoryName} mutation {first.CandidateWithActivationId.Candidate.Id} in '{batchFile.File}' does not select a source expression."

    let mutatedExpressions =
        group.Candidates
        |> List.map (fun located ->
            let indexedCandidate = located.CandidateWithActivationId
            let candidate = indexedCandidate.Candidate
            let candidateStart = sourceOffset batchFile.Source candidate.Range.StartLine candidate.Range.StartColumn
            let candidateEnd = sourceOffset batchFile.Source candidate.Range.EndLine candidate.Range.EndColumn
            if candidateStart < group.StartOffset || candidateEnd > group.EndOffset || candidateEnd <= candidateStart then
                invalidArg (nameof batchFile) $"{categoryName} mutation {candidate.Id} in '{batchFile.File}' has a candidate range outside its mutation site."

            let originalCandidateSource = batchFile.Source.Substring(candidateStart, candidateEnd - candidateStart)
            let candidateReplacementText = candidateReplacement batchFile candidate originalCandidateSource
            let mutatedExpression =
                if candidateStart = group.StartOffset && candidateEnd = group.EndOffset then
                    candidateReplacementText
                else
                    let candidateEdit =
                        { StartOffset = candidateStart - group.StartOffset
                          EndOffset = candidateEnd - group.StartOffset
                          CandidateIds = [ candidate.Id ]
                          CandidateExpressions = []
                          CandidateLocationRanges = []
                          ReplacementText = candidateReplacementText }
                    applyMutationRewrites originalSource (candidateEdit :: children)
                |> fun expression -> expression.Trim()
            if String.IsNullOrWhiteSpace mutatedExpression then
                invalidArg (nameof batchFile) $"{categoryName} mutation {candidate.Id} in '{batchFile.File}' does not produce a source expression."
            { ActivationId = indexedCandidate.ActivationId
              MutatedExpression = mutatedExpression })

    let leadingWhitespaceLength = originalSource.Length - originalSource.TrimStart().Length
    let trailingWhitespaceLength = originalSource.Length - originalSource.TrimEnd().Length
    let leadingWhitespace = originalSource.Substring(0, leadingWhitespaceLength)
    let trailingWhitespace =
        if trailingWhitespaceLength = 0 then ""
        else originalSource.Substring(originalSource.Length - trailingWhitespaceLength)

    let guardedExpression =
        createMutationSelectionExpression
            selectorEnvironmentVariable
            batchFile.Source
            first.MutationSiteRange.StartColumn
            originalExpression
            mutatedExpressions

    { StartOffset = group.StartOffset
      EndOffset = group.EndOffset
      CandidateIds = group.Candidates |> List.map (fun located -> located.CandidateWithActivationId.Candidate.Id)
      CandidateExpressions = mutatedExpressions
      CandidateLocationRanges = []
      ReplacementText = leadingWhitespace + guardedExpression + trailingWhitespace }

let private applyMutationsWithNestedSites (categoryName: string) (selectorEnvironmentVariable: string) (candidateReplacement:
        SourceFileWithMutationCandidates -> Mutation -> string -> string) (batchFile:
        SourceFileWithMutationCandidates) : string =
    let locatedCandidates = locateNestedSiteMutationsForRewrite categoryName batchFile
    let groups = groupNestedSiteMutationRanges locatedCandidates
    validateNestedSiteGroups categoryName batchFile groups
    let rootGroups = findRootNestedSiteGroups groups
    let rootRewrites =
        rootGroups
        |> List.map (createNestedSiteRewrite categoryName selectorEnvironmentVariable candidateReplacement batchFile groups)

    applyMutationRewrites batchFile.Source rootRewrites

let private locateMutationsForRewrite (batchFile: SourceFileWithMutationCandidates) =
        batchFile.Candidates
        |> List.map (fun indexedCandidate ->
            let candidate = indexedCandidate.Candidate
            let mutationSiteRange =
                candidate.CustomMatchClauseContext
                |> Option.map _.PatternRange
                |> Option.orElse candidate.MutationSiteRange
                |> Option.defaultValue candidate.Range
            let startOffset = sourceOffset batchFile.Source mutationSiteRange.StartLine mutationSiteRange.StartColumn
            let patternEndOffset = sourceOffset batchFile.Source mutationSiteRange.EndLine mutationSiteRange.EndColumn
            let endOffset =
                candidate.CustomMatchClauseContext
                |> Option.map (fun context -> sourceOffset batchFile.Source context.ResultRange.EndLine context.ResultRange.EndColumn)
                |> Option.defaultValue patternEndOffset

            if endOffset <= startOffset then
                invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' has an empty or reversed mutation site range."

            { CandidateWithActivationId = indexedCandidate
              MutationSiteRange = mutationSiteRange
              StartOffset = startOffset
              EndOffset = endOffset })

let private candidateRewriteGroupKey (batchFile: SourceFileWithMutationCandidates) (locatedCandidate:
        MutationWithRewriteRange) =
    let candidate = locatedCandidate.CandidateWithActivationId.Candidate
    match getCategory candidate.Kind with
    | RelationalReversal ->
        let operatorStart = sourceOffset batchFile.Source candidate.Range.StartLine candidate.Range.StartColumn
        let operatorEnd = sourceOffset batchFile.Source candidate.Range.EndLine candidate.Range.EndColumn
        locatedCandidate.StartOffset, locatedCandidate.EndOffset, operatorStart, operatorEnd, 0
    | MutationCategory.Custom ->
        match candidate.CustomMatchClauseContext with
        | Some _ -> locatedCandidate.StartOffset, locatedCandidate.EndOffset, 0, 0, 1
        | None -> locatedCandidate.StartOffset, locatedCandidate.EndOffset, 0, 0, 0
    | _ ->
        locatedCandidate.StartOffset, locatedCandidate.EndOffset, 0, 0, locatedCandidate.
                                                                            CandidateWithActivationId.
                                                                            ActivationId

let private createMutatedCustomPatterns
    (batchFile: SourceFileWithMutationCandidates)
    (first: MutationWithRewriteRange)
    (patternSource: string)
    (patternEndOffset: int)
    (sameSiteCandidates: MutationWithRewriteRange list) =
    sameSiteCandidates
    |> List.map (fun located ->
        let indexedCandidate = located.CandidateWithActivationId
        let candidate = indexedCandidate.Candidate
        let candidateContext =
            candidate.CustomMatchClauseContext
            |> Option.defaultWith (fun () ->
                invalidArg (nameof batchFile) $"Custom pattern mutation {candidate.Id} in '{batchFile.File}' has no match-clause context.")
        let casePatternStart = sourceOffset batchFile.Source candidateContext.CasePatternRange.StartLine candidateContext.CasePatternRange.StartColumn
        let casePatternEnd = sourceOffset batchFile.Source candidateContext.CasePatternRange.EndLine candidateContext.CasePatternRange.EndColumn
        let candidateStart = sourceOffset batchFile.Source candidate.Range.StartLine candidate.Range.StartColumn
        let candidateEnd = sourceOffset batchFile.Source candidate.Range.EndLine candidate.Range.EndColumn

        if casePatternStart < first.StartOffset || casePatternEnd > patternEndOffset || casePatternEnd <= casePatternStart then
            invalidArg (nameof batchFile) $"Custom pattern mutation {candidate.Id} in '{batchFile.File}' has an invalid case-pattern range."
        if candidateStart < casePatternStart || candidateEnd > casePatternEnd || candidateEnd <= candidateStart then
            invalidArg (nameof batchFile) $"Custom pattern mutation {candidate.Id} in '{batchFile.File}' has a case name outside its case pattern."
        if String.IsNullOrWhiteSpace candidate.Replacement then
            invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' has an empty replacement."

        let originalCasePattern = batchFile.Source.Substring(casePatternStart, casePatternEnd - casePatternStart)
        let relativeCaseNameStart = candidateStart - casePatternStart
        let relativeCaseNameEnd = candidateEnd - casePatternStart
        let replacementCasePattern =
            originalCasePattern.Substring(0, relativeCaseNameStart)
            + candidate.Replacement
            + originalCasePattern.Substring(relativeCaseNameEnd)
        let relativeCasePatternStart = casePatternStart - first.StartOffset
        let relativeCasePatternEnd = casePatternEnd - first.StartOffset
        let replacementPattern =
            patternSource.Substring(0, relativeCasePatternStart)
            + replacementCasePattern
            + patternSource.Substring(relativeCasePatternEnd)

        indexedCandidate, replacementPattern)

let private createCustomMatchClausesWithLocations
    (batchFile: SourceFileWithMutationCandidates)
    (first: MutationWithRewriteRange)
    (sameSiteCandidates: MutationWithRewriteRange list)
    (selectorEnvironmentVariable: string)
    (context: CustomMatchClauseContext) =
    let hasDifferentClauseContext located =
        match located.CandidateWithActivationId.Candidate.CustomMatchClauseContext with
        | Some candidateContext ->
            candidateContext.PatternRange <> context.PatternRange
            || candidateContext.ResultRange <> context.ResultRange
            || candidateContext.GuardRange <> context.GuardRange
        | None -> true

    if sameSiteCandidates |> List.exists hasDifferentClauseContext then
        invalidArg (nameof batchFile) $"Custom pattern candidates in '{batchFile.File}' do not share one match-clause context."

    let patternEndOffset = sourceOffset batchFile.Source context.PatternRange.EndLine context.PatternRange.EndColumn
    let resultStartOffset = sourceOffset batchFile.Source context.ResultRange.StartLine context.ResultRange.StartColumn
    let resultEndOffset = sourceOffset batchFile.Source context.ResultRange.EndLine context.ResultRange.EndColumn
    if patternEndOffset > resultStartOffset || resultStartOffset >= resultEndOffset || resultEndOffset > first.EndOffset then
        invalidArg (nameof batchFile) $"Custom pattern mutation {first.CandidateWithActivationId.Candidate.Id} in '{batchFile.File}' has an invalid match-clause body range."

    let patternSource = batchFile.Source.Substring(first.StartOffset, patternEndOffset - first.StartOffset)
    let bodySource = batchFile.Source.Substring(resultStartOffset, resultEndOffset - resultStartOffset)
    let beforeBody = batchFile.Source.Substring(patternEndOffset, resultStartOffset - patternEndOffset)
    let newline = if batchFile.Source.Contains("\r\n", StringComparison.Ordinal) then "\r\n" else "\n"
    let clauseIndent = String(' ', max 0 (context.PatternRange.StartColumn - 2))
    let clauseSeparator = newline + clauseIndent + "| "

    let guardParts =
        match context.GuardRange with
        | None -> None
        | Some guardRange ->
            let guardStart = sourceOffset batchFile.Source guardRange.StartLine guardRange.StartColumn
            let guardEnd = sourceOffset batchFile.Source guardRange.EndLine guardRange.EndColumn
            if guardStart < patternEndOffset || guardEnd > resultStartOffset || guardEnd <= guardStart then
                invalidArg (nameof batchFile) $"Custom pattern mutation {first.CandidateWithActivationId
                                                                             .Candidate.Id} in '{batchFile.File}' has an invalid existing match guard."

            Some(
                batchFile.Source.Substring(patternEndOffset, guardStart - patternEndOffset),
                batchFile.Source.Substring(guardStart, guardEnd - guardStart),
                batchFile.Source.Substring(guardEnd, resultStartOffset - guardEnd))

    let selectorExpression =
        $"System.Environment.GetEnvironmentVariable(\"{selectorEnvironmentVariable}\")"

    let replacementPatterns =
        createMutatedCustomPatterns batchFile first patternSource patternEndOffset sameSiteCandidates

    let createClause patternText conditionText =
        match guardParts with
        | None ->
            let prefix = patternText + " when ("
            prefix + conditionText + ")" + beforeBody + bodySource, prefix.Length
        | Some(beforeGuard, existingGuard, afterGuard) ->
            let prefix = patternText + beforeGuard + "(" + existingGuard + ") && ("
            prefix + conditionText + ")" + afterGuard + bodySource, prefix.Length

    let replacementClauses: (string * RewrittenCandidateLocationReferenced list) list =
        replacementPatterns
        |> List.map (fun (indexedCandidate, patternText) ->
            let condition = $"{selectorExpression} = \"{indexedCandidate.ActivationId}\""
            let clauseText, conditionStart = createClause patternText condition
            clauseText,
            [ { ActivationId = indexedCandidate.ActivationId
                StartOffset = 0
                EndOffset = patternText.Length }
              { ActivationId = indexedCandidate.ActivationId
                StartOffset = conditionStart
                EndOffset = conditionStart + condition.Length } ])

    let fallbackConditions =
        sameSiteCandidates
        |> List.map (fun located ->
            let runtimeIndex = located.CandidateWithActivationId.ActivationId
            runtimeIndex, $"{selectorExpression} <> \"{runtimeIndex}\"")
    let fallbackCondition = fallbackConditions |> List.map snd |> String.concat " && "
    let fallbackClause, fallbackConditionStart = createClause patternSource fallbackCondition
    let fallbackLocations =
        let selectorLocations =
            fallbackConditions
            |> List.mapi (fun conditionIndex (activationId, condition) ->
                let conditionOffset =
                    fallbackConditions
                    |> List.take conditionIndex
                    |> List.sumBy (fun (_, previousCondition) -> previousCondition.Length + 4)
                { ActivationId = activationId
                  StartOffset = fallbackConditionStart + conditionOffset
                  EndOffset = fallbackConditionStart + conditionOffset + condition.Length })

        selectorLocations

    let clauses = replacementClauses @ [ fallbackClause, fallbackLocations ]
    let replacementText = clauses |> List.map fst |> String.concat clauseSeparator
    let _, locationRanges =
        clauses
        |> List.fold (fun (offset, locations) (clauseText, clauseLocations) ->
            let shiftedLocations =
                clauseLocations
                |> List.map (fun location ->
                    { location with
                        StartOffset = offset + location.StartOffset
                        EndOffset = offset + location.EndOffset })
            offset + clauseText.Length + clauseSeparator.Length, locations @ shiftedLocations)
            (0, [])

    replacementText, locationRanges

let private createMutationRewrites locatedCandidates batchFile selectorEnvironmentVariable      =
    locatedCandidates
    |> List.groupBy (candidateRewriteGroupKey batchFile)
    |> List.map snd
    |> List.map (fun sameSiteCandidates ->
        let first = List.head sameSiteCandidates
        let originalSource = batchFile.Source.Substring(first.StartOffset, first.EndOffset - first.StartOffset)
        let originalExpression = originalSource.Trim()
        if String.IsNullOrWhiteSpace originalExpression then
            let candidate = first.CandidateWithActivationId.Candidate
            invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' does not select a source expression."

        let mutatedExpressions =
            sameSiteCandidates
            |> List.map (fun locatedCandidate ->
                let indexedCandidate = locatedCandidate.CandidateWithActivationId
                let candidate = indexedCandidate.Candidate
                if String.IsNullOrWhiteSpace candidate.Replacement then
                    invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' has an empty replacement."

                let mutatedExpression =
                    match candidate.MutationSiteRange with
                    | None -> candidate.Replacement
                    | Some _ ->
                        let operatorStart = sourceOffset batchFile.Source candidate.Range.StartLine candidate.Range.StartColumn
                        let operatorEnd = sourceOffset batchFile.Source candidate.Range.EndLine candidate.Range.EndColumn
                        if operatorStart < first.StartOffset || operatorEnd > first.EndOffset || operatorEnd <= operatorStart then
                            invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' has an operator range outside its mutation site."

                        let relativeOperatorStart = operatorStart - first.StartOffset
                        let relativeOperatorEnd = operatorEnd - first.StartOffset
                        originalSource.Substring(0, relativeOperatorStart)
                        + candidate.Replacement
                        + originalSource.Substring(relativeOperatorEnd)

                let expressionText = mutatedExpression.Trim()
                if String.IsNullOrWhiteSpace expressionText then
                    invalidArg (nameof batchFile) $"Mutation {candidate.Id} in '{batchFile.File}' does not produce a source expression."

                { ActivationId = indexedCandidate.ActivationId
                  MutatedExpression = expressionText })

        let leadingWhitespaceLength = originalSource.Length - originalSource.TrimStart().Length
        let trailingWhitespaceLength = originalSource.Length - originalSource.TrimEnd().Length
        let leadingWhitespace = originalSource.Substring(0, leadingWhitespaceLength)
        let trailingWhitespace =
            if trailingWhitespaceLength = 0 then ""
            else originalSource.Substring(originalSource.Length - trailingWhitespaceLength)

        let customMatchClauses =
            first.CandidateWithActivationId.Candidate.CustomMatchClauseContext
            |> Option.map (createCustomMatchClausesWithLocations batchFile first sameSiteCandidates selectorEnvironmentVariable)

        let guardedExpression =
            createMutationSelectionExpression
                selectorEnvironmentVariable
                batchFile.Source
                first.MutationSiteRange.StartColumn
                originalExpression
                mutatedExpressions

        { StartOffset = first.StartOffset
          EndOffset = first.EndOffset
          CandidateIds = sameSiteCandidates |> List.map (fun located -> located.CandidateWithActivationId.Candidate.Id)
          CandidateExpressions = mutatedExpressions
          CandidateLocationRanges = customMatchClauses |> Option.map snd |> Option.defaultValue []
          ReplacementText =
            customMatchClauses
            |> Option.map fst
            |> Option.defaultValue (leadingWhitespace + guardedExpression + trailingWhitespace) })
    |> List.sortBy (fun edit -> edit.StartOffset)

let private tryLocateMutationBranchInRewrittenSource
    (selectorEnvironmentVariable: string)
    (edit: MutationRewrite)
    (offsetShift: int)
    (mutatedExpressionWithActivationId: MutatedExpressionWithActivationId) : RewrittenCandidateLocation option =
    let selectorText =
        $"GetEnvironmentVariable(\"{selectorEnvironmentVariable}\") = \"{mutatedExpressionWithActivationId.ActivationId}\" then"
    let selectorStart = edit.ReplacementText.IndexOf(selectorText, StringComparison.Ordinal)
    if selectorStart < 0 then
        None
    else
        let guardStart = edit.ReplacementText.LastIndexOf("if ", selectorStart, StringComparison.Ordinal)
        let candidateStart =
            if guardStart > 0 && edit.ReplacementText[guardStart - 1] = '(' then guardStart - 1
            else guardStart
        let expressionStart =
            edit.ReplacementText.IndexOf(
                mutatedExpressionWithActivationId.MutatedExpression,
                selectorStart + selectorText.Length,
                StringComparison.Ordinal)
        if expressionStart < 0 then
            None
        else
            Some
                { ActivationId = mutatedExpressionWithActivationId.ActivationId
                  StartOffset = edit.StartOffset + offsetShift + candidateStart
                  EndOffset = edit.StartOffset + offsetShift + expressionStart + mutatedExpressionWithActivationId.MutatedExpression.Length }

let private mapCustomPatternLocationsToRewrittenSource (edit: MutationRewrite) (offsetShift: int) : RewrittenCandidateLocation list =
    edit.CandidateLocationRanges
    |> List.map (fun location ->
        { ActivationId = location.ActivationId
          StartOffset = edit.StartOffset + offsetShift + location.StartOffset
          EndOffset = edit.StartOffset + offsetShift + location.EndOffset })

let private locateSingleCandidateRewrite
    (indexedCandidate: MutationWithActivationId)
    (edit: MutationRewrite)
    (offsetShift: int) : RewrittenCandidateLocation =
    { ActivationId = indexedCandidate.ActivationId
      StartOffset = edit.StartOffset + offsetShift
      EndOffset = edit.StartOffset + offsetShift + edit.ReplacementText.Length }

let private collectCustomPatternLocations (edit: MutationRewrite) (offsetShift: int) (locations:
        RewrittenCandidateLocation list) =
    let patternLocations = mapCustomPatternLocationsToRewrittenSource edit offsetShift
    List.append (List.rev patternLocations) locations

let private collectMutationBranchLocations
    (selectorEnvironmentVariableName: string)
    (edit: MutationRewrite)
    (offsetShift: int)
    (locations: RewrittenCandidateLocation list) =
    let branchLocations =
        edit.CandidateExpressions
        |> List.choose (tryLocateMutationBranchInRewrittenSource selectorEnvironmentVariableName edit offsetShift)

    List.append (List.rev branchLocations) locations

let private locateCandidatesInRewrittenSource (selectorEnvironmentVariable: string) (edits: MutationRewrite list) (batchFile:
        SourceFileWithMutationCandidates) =
    let _, candidateLocations =
        edits
        |> List.sortBy (fun edit -> edit.StartOffset)
        |> List.fold (fun (offsetShift, locations) edit ->
            let candidatesForEdit =
                batchFile.Candidates
                |> List.filter (fun indexed -> List.contains indexed.Candidate.Id edit.CandidateIds)

            let locations =
                if not (List.isEmpty edit.CandidateLocationRanges) then
                    collectCustomPatternLocations edit offsetShift locations
                else
                    match candidatesForEdit with
                    | [ indexedCandidate ] ->
                        locateSingleCandidateRewrite indexedCandidate edit offsetShift :: locations
                    | _ ->
                        collectMutationBranchLocations selectorEnvironmentVariable edit offsetShift locations

            let replacedLength = edit.EndOffset - edit.StartOffset
            offsetShift + edit.ReplacementText.Length - replacedLength, locations
        ) (0, [])

    List.rev candidateLocations

/// Wrap every candidate expression in a runtime selector and retain generated locations for attribution.
let private applyMutationsWithNonOverlappingRewritesAndLocations (selectorEnvironmentVariable: string) (batchFile:
        SourceFileWithMutationCandidates) :
    RewrittenSourceWithLocations =
    let locatedCandidates = locateMutationsForRewrite batchFile

    let edits = createMutationRewrites locatedCandidates batchFile selectorEnvironmentVariable

    let overlappingEdits =
        edits
        |> List.pairwise
        |> List.tryFind (fun (first, second) -> first.EndOffset > second.StartOffset)

    match overlappingEdits with
    | Some (first, second) ->
        let candidateIds edit = edit.CandidateIds |> List.map string |> String.concat ", "
        invalidArg (nameof batchFile) $"Mutation ranges {candidateIds first} and {candidateIds second} overlap in '{batchFile.File}'; these rewrites cannot be combined."
    | None ->
        let rewrittenSource = applyMutationRewrites batchFile.Source edits

        let candidateLocations = locateCandidatesInRewrittenSource selectorEnvironmentVariable edits batchFile

        { Source = rewrittenSource
          CandidateLocations = candidateLocations }

let private applyMutationsWithNonOverlappingRewrites (mutationSelector: ActivationVariable) (batchFile:
        SourceFileWithMutationCandidates) : SourceCode =
    (applyMutationsWithNonOverlappingRewritesAndLocations mutationSelector batchFile).Source

let applyBuiltInMutations (batchFile: SourceFileWithMutationCandidates) : SourceCode =
    match batchFile.Candidates with
    | [] -> batchFile.Source
    | first :: _ ->
        let category = getCategory first.Candidate.Kind
        if batchFile.Candidates |> List.exists (fun indexed -> getCategory indexed.Candidate.Kind <> category) then
            invalidArg (nameof batchFile) "A runtime mutation batch file must contain candidates from only one category."

        let selectorEnvironmentVariableName = getMutationSelectorEnvironmentVariableName category
        match category with
        | Arithmetic ->
            applyMutationsWithNestedSites "Arithmetic" selectorEnvironmentVariableName MutationExpressions.arithmeticOperatorReplacement batchFile
        | Conditional ->
            applyMutationsWithNestedSites "Conditional" selectorEnvironmentVariableName MutationExpressions.conditionalOperatorReplacement batchFile
        | Option ->
            applyMutationsWithNestedSites "Option" selectorEnvironmentVariableName (MutationExpressions.completeExpressionReplacement "Option") batchFile
        | ReturnListValue ->
            applyMutationsWithNestedSites "ReturnListValue" selectorEnvironmentVariableName (MutationExpressions.completeExpressionReplacement "ReturnListValue") batchFile
        | ControlFlow ->
            applyMutationsWithNestedSites "ControlFlow" selectorEnvironmentVariableName MutationExpressions.controlFlowConditionReplacement batchFile
        | Equality
        | RelationalBoundary
        | RelationalReversal
        | Boolean -> applyMutationsWithNonOverlappingRewrites selectorEnvironmentVariableName batchFile
        | MutationCategory.Custom ->
            invalidArg (nameof batchFile) "applyBuiltInMutations handles built-in mutation categories only; use applyCustomMutations for custom candidates."

let applyCustomMutations (batchFile: SourceFileWithMutationCandidates) : RewrittenSourceWithLocations =
    match batchFile.Candidates with
    | [] ->
        { Source = batchFile.Source
          CandidateLocations = [] }
    | first :: _ ->
        if batchFile.Candidates |> List.exists (fun indexed -> getCategory indexed.Candidate.Kind <> MutationCategory.Custom) then
            invalidArg (nameof batchFile) "A custom runtime mutation batch cannot contain built-in candidates."

        let category = getCategory first.Candidate.Kind
        match category with
        | MutationCategory.Custom ->
            let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariableName category
            applyMutationsWithNonOverlappingRewritesAndLocations selectorEnvironmentVariable batchFile
        | _ -> invalidArg (nameof batchFile) "A custom runtime mutation batch must contain only custom candidates."

(* Legacy per-file apply/test/restore flow, retained but not used by the category-batched workspace flow.
let processFile (file : string) (workFolder : string) (workTestPrj : string) (allowedBuiltInCategories : MutationCategory list) (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) solutionRoot timeoutSeconds (collector : TimingCollector) (splitMode : bool) (testArtifactCache : string option) (solutionArtifactCache : string option) (onTestPrefix : int * string -> unit) (onTestSuffix : TestRunnerOutcome * Stopwatch -> unit) : list<MutationResult> =
    // Restore build artifacts at file boundary so each file starts from a clean baseline
    // Within a file, obj/bin persist to enable incremental compilation
    let workTestPrjDir =
        match Path.GetDirectoryName workTestPrj with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    match testArtifactCache with
    | Some cache -> restoreBuildArtifacts cache workTestPrjDir
    | None -> ()
    match solutionArtifactCache with
    | Some cache -> restoreBuildArtifacts cache workFolder
    | None -> ()

    let source = File.ReadAllText(file)
    let parseResult = CompilerDiagnostics.parseFile file source

    let checkResults = CompilerDiagnostics.tryTypeCheckSourceForMutationDiscovery file source

    // Time candidate discovery
    let candidates =
        findMutationCandidatesWithSemanticCheck discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parseResult.ParseTree checkResults
        |> List.map (enrich allowedCustomMutations)

    let fileName = Path.GetFileName file
    printColor ConsoleColor.DarkGray $"mutating {fileName}: {List.length candidates} candidates found"

    // Time file copy
    let workFile = copyFileToWorkFolder file solutionRoot workFolder

    let results =
        candidates
        |> List.map (fun candidate ->
            // Apply mutation to the COPY in the work folder
            let workCandidate = { candidate with File = workFile }

            applyMutation workCandidate

            // Print prefix before testing
            onTestPrefix (candidate.Range.StartLine, string candidate.Kind)
            let testOutcome = test workTestPrj solutionRoot timeoutSeconds splitMode (Some collector)
            onTestSuffix (testOutcome, testSw)
            let outcome = Sabota.Report.mutationOutcomeFromRunnerOutcome candidate.SurvivorInterpretation testOutcome

            restoreFile file workFile

            Sabota.Report.createMutationResult candidate source outcome
        )

    results
*)
    
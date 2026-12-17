module Sabota.Mutator

open System
open System.IO
open FSharp.Compiler.CodeAnalysis
open Sabota.FilesTypes
open Sabota.MuationDefinitions
open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.MutatorTypes
open Sabota.Types.AliasTypes
open Sabota.VisitorTypes
open Sabota.Visitor
open Sabota.WorkspaceTypes


let private mutationChecker = FSharpChecker.Create()

/// Generate a link to the file at the given line number
let generateLink (file: string) (range: FSharp.Compiler.Text.Range) : string =
    let line = range.StartLine
    $"file://{file}#L{line}"

let private splitLines (source: string) : string array =
    source.Replace("\r\n", "\n").Split('\n')

/// Extract a line from source text by 1-based line number; returns empty string if out of bounds
let getLine (source: string) (lineNumber: int) : string =
    let lines = splitLines source
    if lineNumber >= 1 && lineNumber <= lines.Length then
        lines[lineNumber - 1]
    else
        ""

/// Generate a code snippet showing the previous line, current line, and next line
/// Format: "prev_line\n> current_line\nnext_line"
let generatePreviewOriginal (source: string) (range: FSharp.Compiler.Text.Range) : string =
    let currentLine = range.StartLine
    let prevLine = getLine source (currentLine - 1)
    let current = getLine source currentLine
    let nextLine = getLine source (currentLine + 1)

    let parts =
        [
            if prevLine <> "" then $"    {prevLine}"
            $"  > {current}"
            if nextLine <> "" then $"    {nextLine}"
        ]
    String.concat "\n" parts

let private stripNotCondition (text: string) =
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

/// Extract the condition after a leading "not" for the mutation preview.
let stripNotForPreview (text: string) : string =
    stripNotCondition text

/// Generate a code snippet with the mutation highlighted using HTML span tags
/// The mutated token is wrapped in <span class="mutation-highlight"> for red bold styling in the HTML report
/// Uses the Range to extract the actual original text from the source and replace it with the mutation.
let generatePreviewMutated (source: string) (range: FSharp.Compiler.Text.Range) (original: string) (mutated: string) : string =
    let lines = splitLines source
    let redBold = "<span class=\"mutation-highlight\">"
    let reset = "</span>"

    // FSharp.Compiler.Text range: lines are 1-based, columns are 0-based,
    // and the end column is exclusive.
    let startLine = range.StartLine - 1
    let startCol =
        if (original = "if condition then" || original = "if not condition then") && range.StartColumn > 0 then
            range.StartColumn - 1
        else
            range.StartColumn
    let endLine = range.EndLine - 1
    let endCol = range.EndColumn

    // Extract the actual source text at the range for ControlFlow mutations
    let rangeText =
        if startLine = endLine && startCol < lines[startLine].Length then
            let len = min (endCol - startCol) (lines[startLine].Length - startCol)
            if len > 0 then lines[startLine].Substring(startCol, len).Trim() else ""
        else
            ""

    let highlightedMutated =
        // For ControlFlow mutations, construct the replacement from the actual source text
        // The F# parser includes the leading space after "if" in the condition's range,
        // so we need to preserve that space in the replacement
        // Only highlight the added/removed "not" keyword in red
        if rangeText <> "" && original = "if condition then" then
            // ConditionToNotCondition: highlight only "not" in red
            $" {redBold}not{reset} ({rangeText})"
        elif rangeText <> "" && original = "if not condition then" then
            // NotConditionToCondition: highlight the stripped condition (where "not" was removed) in red
            $" {redBold}{stripNotForPreview rangeText}{reset}"
        else
            $"{redBold}{mutated}{reset}"

    // Build the mutated source by replacing the range with the highlighted mutation
    let sb = System.Text.StringBuilder()

    // lines before the range
    for i in 0 .. startLine - 1 do
        sb.Append(lines[i]).Append('\n') |> ignore

    if startLine = endLine then
        // single-line replacement
        let line = lines[startLine]
        // For ReturnListValueToEmpty, the F# compiler range may include a leading character
        // before the '[' (e.g., in "returnCollection[0]", the range may start at 'n' instead of '[').
        // Find the actual '[' within the range and preserve any leading characters.
        let leadingExtra =
            if original = "[...]" then
                let rangeLen = min (endCol - startCol) (line.Length - startCol)
                let rangeText =
                    if startCol < line.Length && rangeLen > 0 then
                        line.Substring(startCol, rangeLen)
                    else
                        ""
                let trimmed = rangeText.TrimStart()
                let leadingLen = rangeText.Length - trimmed.Length
                let bracketIndex = trimmed.IndexOf('[')
                if bracketIndex > 0 then
                    rangeText.Substring(0, leadingLen + bracketIndex)
                elif leadingLen > 0 then
                    rangeText.Substring(0, leadingLen)
                else
                    ""
            else
                ""
        let before = if startCol > 0 then line.Substring(0, startCol) else ""
        let after = if endCol < line.Length then line.Substring(endCol) else ""
        sb.Append(before).Append(leadingExtra).Append(highlightedMutated).Append(after).Append('\n') |> ignore
    else
        // multi-line replacement
        let startLineText = lines[startLine]
        // For ReturnListValueToEmpty, preserve leading characters before '[' in multi-line case too
        let multiLineLeadingExtra =
            if original = "[...]" then
                let rangeLen = min (endCol - startCol) (startLineText.Length - startCol)
                let rangeText =
                    if startCol < startLineText.Length && rangeLen > 0 then
                        startLineText.Substring(startCol, rangeLen)
                    else
                        ""
                let trimmed = rangeText.TrimStart()
                let leadingLen = rangeText.Length - trimmed.Length
                let bracketIndex = trimmed.IndexOf('[')
                if bracketIndex > 0 then
                    rangeText.Substring(0, leadingLen + bracketIndex)
                elif leadingLen > 0 then
                    rangeText.Substring(0, leadingLen)
                else
                    ""
            else
                ""
        let before = if startCol > 0 then startLineText.Substring(0, startCol) else ""
        sb.Append(before).Append(multiLineLeadingExtra).Append(highlightedMutated).Append('\n') |> ignore

    // lines after the range
    for i in endLine + 1 .. lines.Length - 1 do
        sb.Append(lines[i]).Append('\n') |> ignore

    let mutatedSource = sb.ToString()

    // Now generate the preview snippet from the mutated source, centered on the start line
    let currentLine = range.StartLine
    let prevLine = getLine mutatedSource (currentLine - 1)
    let current = getLine mutatedSource currentLine
    let nextLine = getLine mutatedSource (currentLine + 1)

    let parts =
        [
            if prevLine <> "" then $"    {prevLine}"
            $"  > {current}"
            if nextLine <> "" then $"    {nextLine}"
        ]
    String.concat "\n" parts
    
    
let createMutationResult (candidate: Mutation) (source: string) (outcome: MutationOutcome) =
    {
        MutationId = candidate.Id
        MutationType = candidate.Kind
        File = candidate.File
        Range = candidate.Range
        Original = candidate.Original
        Mutated = candidate.Replacement
        Outcome = outcome
        PreviewOriginal = generatePreviewOriginal source candidate.Range
        PreviewMutated = generatePreviewMutated source candidate.Range candidate.Original candidate.Replacement
        Link = generateLink candidate.File candidate.Range
    }

let mutationOutcomeFromRunnerOutcome (survivorInterpretation: string) (testOutcome: RunnerOutcome) : MutationOutcome =
    match testOutcome with
    | OutcomeBuildFailed ->
        {
            Status = MutationStatus.BuildFailed
            Interpretation = "Build failed."
        }
    | OutcomeTestsFailed ->
        {
            Status = MutationStatus.Killed
            Interpretation = "Tests detected the behavioural change."
        }
    | OutcomeTestsPassed ->
        {
            Status = MutationStatus.Survived
            Interpretation = survivorInterpretation
        }
    | OutcomeTestsTimedOut ->
        {
            Status = MutationStatus.TimedOut
            Interpretation = "Test execution timed out."
        }
    | OutcomeBuildTimedOut ->
        {
            Status = MutationStatus.TimedOut
            Interpretation = "Build execution timed out."
        }
    
let private typeCheckFile (checker: FSharpChecker) (file: string) (source: string) =
    let scriptFile = Path.ChangeExtension(file, ".fsx")
    let sourceText = FSharp.Compiler.Text.SourceText.ofString source

    try
        let projectOptions, _ =
            checker.GetProjectOptionsFromScript(scriptFile, sourceText, assumeDotNetFramework = false)
            |> Async.RunSynchronously

        let _, checkAnswer =
            checker.ParseAndCheckFileInProject(scriptFile, 0, sourceText, projectOptions)
            |> Async.RunSynchronously

        match checkAnswer with
        | FSharpCheckFileAnswer.Succeeded checkResults -> Some checkResults
        | FSharpCheckFileAnswer.Aborted ->
            eprintfn "Unable to type-check %s; arithmetic mutation candidates are excluded." file
            None
    with error ->
        eprintfn "Unable to type-check %s: %s; arithmetic mutation candidates are excluded." file error.Message
        None

let private parseFile (file: string) (source: string) =
    let parsingOptions =
        { FSharpParsingOptions.Default with
            SourceFiles = [| file |] }

    mutationChecker.ParseFile(
        file,
        FSharp.Compiler.Text.SourceText.ofString source,
        parsingOptions)
    |> Async.RunSynchronously

let private discoverMutationFileFromParsedInput (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (file: string) (allowedBuiltInCategories: MutationCategory list) (source: string) parsedInput :
    SourceFileWithDiscoveredCandidates =
    let checkResults = typeCheckFile mutationChecker file source

    let candidates =
        findMutationCandidatesWithSemanticCheck discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput checkResults
        |> List.map (enrich allowedCustomMutations)

    { File = file
      Source = source
      Candidates = candidates }

/// Parse a single file and retain its original source with the enriched candidates.
let discoverMutationFileWithUnionCases (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (file : string) (allowedBuiltInCategories: MutationCategory list) :
    SourceFileWithDiscoveredCandidates =
    let source = File.ReadAllText(file)
    let parseResult = parseFile file source
    discoverMutationFileFromParsedInput allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories source parseResult.ParseTree

/// Parse a single file and return all mutation candidates enriched with definitions.
let discoverMutationsForFileWithUnionCases (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (file : string) (allowedBuiltInCategories: MutationCategory list) :
    Mutation list =
    (discoverMutationFileWithUnionCases allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories).Candidates

/// Discover candidates from all target files while retaining source for later reporting.
let discoverMutationFilesWithUnionCases (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (files: string list) (allowedBuiltInCategories: MutationCategory list) :
    SourceFileWithDiscoveredCandidates list =
    files
    |> List.map (fun file ->
        discoverMutationFileWithUnionCases allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories)

let discoverMutationsForFile (allowedCustomMutations: Map<string, MutationDefinition>) (file : string) (allowedBuiltInCategories : MutationCategory list) :
    Mutation list =
    let source = File.ReadAllText file
    let parseResult = parseFile file source
    let discoveredUnionCases = UnionDiscovery.discoverUnionCasesInParsedInput source parseResult.ParseTree

    (discoverMutationFileFromParsedInput
        allowedCustomMutations
        discoveredUnionCases
        file
        allowedBuiltInCategories
        source
        parseResult.ParseTree)
        .Candidates

/// Assign one-based runtime indices in file discovery order and candidate source order.
let assignRuntimeIndices (discoveries: SourceFileWithDiscoveredCandidates list) : SourceFileWithMutationCandidates list =
    let mutable nextRuntimeIndex = 1

    discoveries
    |> List.map (fun discovery ->
        let candidates =
            discovery.Candidates
            |> List.map (fun candidate ->
                let indexedCandidate =
                    { ActivationId = nextRuntimeIndex
                      Candidate = candidate }
                nextRuntimeIndex <- nextRuntimeIndex + 1
                indexedCandidate)

        { File = discovery.File
          Source = discovery.Source
          Candidates = candidates })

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

let private arithmeticOperatorReplacement (batchFile: SourceFileWithMutationCandidates) (candidate: Mutation) (originalOperator: string) =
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

let private conditionalOperatorReplacement (batchFile: SourceFileWithMutationCandidates) (candidate: Mutation) (originalOperator: string) =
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

let private completeExpressionReplacement (categoryName: string) (batchFile: SourceFileWithMutationCandidates) (candidate:
        Mutation) (_: string) =
    if String.IsNullOrWhiteSpace candidate.Replacement then
        invalidArg (nameof batchFile) $"{categoryName} mutation {candidate.Id} in '{batchFile.File}' has an empty replacement."

    candidate.Replacement

let private controlFlowConditionReplacement (batchFile: SourceFileWithMutationCandidates) (candidate: Mutation) (conditionSource: string) =
    let condition = conditionSource.Trim()
    if String.IsNullOrWhiteSpace condition then
        invalidArg (nameof batchFile) $"ControlFlow mutation {candidate.Id} in '{batchFile.File}' has an empty condition."

    match candidate.Kind with
    | BuiltIn ConditionToNotCondition -> $"not ({condition})"
    | BuiltIn NotConditionToCondition -> stripNotCondition condition
    | _ -> invalidArg (nameof batchFile) $"ControlFlow mutation {candidate.Id} in '{batchFile.File}' has an unsupported mutation kind."

// Arithmetic, Conditional, Option, ReturnListValue, and ControlFlow mutations use this path.
// Their sites can be nested, but overlapping ranges must be nested or are rejected.
let private locateNestedSiteMutationRanges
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

let rec private findFirstUnsupportedNestedSiteOverlap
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
        | None -> findFirstUnsupportedNestedSiteOverlap laterGroups
    | [] -> None

let private validateNestedSiteGroups
    (categoryName: string)
    (batchFile: SourceFileWithMutationCandidates)
    (groups: MutationWithRewriteRangeGroup list)
    : unit =
    let unsupportedOverlap = findFirstUnsupportedNestedSiteOverlap groups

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

let rec private renderNestedSiteGroup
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
              ReplacementText = (renderNestedSiteGroup categoryName selectorEnvironmentVariable candidateReplacement batchFile groups child).ReplacementText })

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
        if originalExpression.Contains('\n') then
            let newline = if batchFile.Source.Contains("\r\n", StringComparison.Ordinal) then "\r\n" else "\n"
            let conditionalIndent = String(' ', first.MutationSiteRange.StartColumn + 1)
            let branchIndent = String(' ', first.MutationSiteRange.StartColumn + 4)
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

    { StartOffset = group.StartOffset
      EndOffset = group.EndOffset
      CandidateIds = group.Candidates |> List.map (fun located -> located.CandidateWithActivationId.Candidate.Id)
      CandidateExpressions = mutatedExpressions
      CandidateLocationRanges = []
      ReplacementText = leadingWhitespace + guardedExpression + trailingWhitespace }

let private applyMutationsWithNestedSites (categoryName: string) (selectorEnvironmentVariable: string) (candidateReplacement:
        SourceFileWithMutationCandidates -> Mutation -> string -> string) (batchFile:
        SourceFileWithMutationCandidates) : string =
    let locatedCandidates = locateNestedSiteMutationRanges categoryName batchFile
    let groups = groupNestedSiteMutationRanges locatedCandidates
    validateNestedSiteGroups categoryName batchFile groups
    let rootGroups = findRootNestedSiteGroups groups
    let rootRewrites =
        rootGroups
        |> List.map (renderNestedSiteGroup categoryName selectorEnvironmentVariable candidateReplacement batchFile groups)

    applyMutationRewrites batchFile.Source rootRewrites

let private locateCandidateRewriteRanges (batchFile: SourceFileWithMutationCandidates) =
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

let private renderCustomMatchClauses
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

    let renderClause patternText conditionText =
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
            let clauseText, conditionStart = renderClause patternText condition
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
    let fallbackClause, fallbackConditionStart = renderClause patternSource fallbackCondition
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
            |> Option.map (renderCustomMatchClauses batchFile first sameSiteCandidates selectorEnvironmentVariable)

        let guardedExpression =
            if originalExpression.Contains('\n') then
                let newline = if batchFile.Source.Contains("\r\n", StringComparison.Ordinal) then "\r\n" else "\n"
                let conditionalIndent = String(' ', first.MutationSiteRange.StartColumn + 1)
                let branchIndent = String(' ', first.MutationSiteRange.StartColumn + 4)
                let indentBranch (expression: string) =
                    let lines = expression.Replace("\r\n", "\n").Split('\n')
                    lines
                    |> Array.mapi (fun index line ->
                        let branchLine =
                            if index = 0 then "(" + line
                            else line
                        let branchLine =
                            if index = lines.Length - 1 then branchLine + ")"
                            else branchLine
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

let private createRewrittenSource (edits: MutationRewrite list) (batchFile: SourceFileWithMutationCandidates) =
    edits
    |> List.sortByDescending (fun edit -> edit.StartOffset)
    |> List.fold (fun (source: string) (edit: MutationRewrite) ->
        source.Substring(0, edit.StartOffset)
        + edit.ReplacementText
        + source.Substring(edit.EndOffset)) batchFile.Source

let private tryLocateCandidateConditional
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

let private collectConditionalCandidateLocations
    (selectorEnvironmentVariable: string)
    (edit: MutationRewrite)
    (offsetShift: int)
    (locations: RewrittenCandidateLocation list) =
    let branchLocations =
        edit.CandidateExpressions
        |> List.choose (tryLocateCandidateConditional selectorEnvironmentVariable edit offsetShift)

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
                        collectConditionalCandidateLocations selectorEnvironmentVariable edit offsetShift locations

            let replacedLength = edit.EndOffset - edit.StartOffset
            offsetShift + edit.ReplacementText.Length - replacedLength, locations
        ) (0, [])

    List.rev candidateLocations

/// Wrap every candidate expression in a runtime selector and retain generated locations for attribution.
let private applyMutationsWithNonOverlappingRewritesAndLocations (selectorEnvironmentVariable: string) (batchFile:
        SourceFileWithMutationCandidates) :
    RewrittenSourceWithLocations =
    let locatedCandidates = locateCandidateRewriteRanges batchFile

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
        let rewrittenSource = createRewrittenSource edits batchFile

        let candidateLocations = locateCandidatesInRewrittenSource selectorEnvironmentVariable edits batchFile

        { Source = rewrittenSource
          CandidateLocations = candidateLocations }

let private applyMutationsWithNonOverlappingRewrites (selectorEnvironmentVariable: string) (batchFile:
        SourceFileWithMutationCandidates) : string =
    (applyMutationsWithNonOverlappingRewritesAndLocations selectorEnvironmentVariable batchFile).Source

let private sameMutationCategory firstKind secondKind =
    getCategory firstKind = getCategory secondKind

let applyMutations (batchFile: SourceFileWithMutationCandidates) : string =
    match batchFile.Candidates with
    | [] -> batchFile.Source
    | first :: _ ->
        let category = getCategory first.Candidate.Kind
        if batchFile.Candidates |> List.exists (fun indexed -> not (sameMutationCategory first.Candidate.Kind indexed.Candidate.Kind)) then
            invalidArg (nameof batchFile) "A runtime mutation batch file must contain candidates from only one category."

        let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariable category
        match category with
        | Arithmetic ->
            applyMutationsWithNestedSites "Arithmetic" selectorEnvironmentVariable arithmeticOperatorReplacement batchFile
        | Conditional ->
            applyMutationsWithNestedSites "Conditional" selectorEnvironmentVariable conditionalOperatorReplacement batchFile
        | Option ->
            applyMutationsWithNestedSites "Option" selectorEnvironmentVariable (completeExpressionReplacement "Option") batchFile
        | ReturnListValue ->
            applyMutationsWithNestedSites "ReturnListValue" selectorEnvironmentVariable (completeExpressionReplacement "ReturnListValue") batchFile
        | ControlFlow ->
            applyMutationsWithNestedSites "ControlFlow" selectorEnvironmentVariable controlFlowConditionReplacement batchFile
        | Equality
        | RelationalBoundary
        | RelationalReversal
        | Boolean
        | MutationCategory.Custom -> applyMutationsWithNonOverlappingRewrites selectorEnvironmentVariable batchFile

let applyCustomMutationsWithLocations (batchFile: SourceFileWithMutationCandidates) : RewrittenSourceWithLocations =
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
            let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariable category
            applyMutationsWithNonOverlappingRewritesAndLocations selectorEnvironmentVariable batchFile
        | _ -> invalidArg (nameof batchFile) "A custom runtime mutation batch must contain only custom candidates."

/// Summarize candidates discovered from the retained per-file source data.
let summarizeMutationsFiles (files: string list) (discoveries: SourceFileWithDiscoveredCandidates list) : DiscoverySummary =
    let fileSummaries =
        discoveries
        |> List.map (fun discovery ->
            { File = discovery.File
              MutationCount = List.length discovery.Candidates })

    let allCandidates = discoveries |> List.collect _.Candidates
    let categories =
        allCandidates
        |> List.map (fun c -> getCategory c.Kind)
        |> List.countBy id
        |> List.map (fun (cat, count) -> { Category = cat; Count = count })
        |> List.sortByDescending (fun c -> c.Count)

    {
        TotalFiles = List.length files
        TotalMutations = List.length allCandidates
        Files = fileSummaries
        Categories = categories
    }

/// Scan all target files and return a summary of discovered mutations per file.
let discoverAllMutationsWithUnionCases (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (files : string list) (allowedBuiltInCategories : MutationCategory list) : DiscoverySummary =
    discoverMutationFilesWithUnionCases allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories
    |> summarizeMutationsFiles files

let discoverAllMutations (allowedCustomMutations: Map<string, MutationDefinition>) (files : string list) (allowedBuiltInCategories : MutationCategory list) : DiscoverySummary =
    let parsedFiles =
        files
        |> List.map (fun file ->
            let source = File.ReadAllText file
            let parseResult = parseFile file source
            file, source, parseResult.ParseTree)

    let discoveredUnionCases =
        parsedFiles
        |> List.collect (fun (_, source, parsedInput) -> UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput)
        |> List.distinctBy _.Name

    let discoveries =
        parsedFiles
        |> List.map (fun (file, source, parsedInput) ->
            discoverMutationFileFromParsedInput allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories source parsedInput)

    summarizeMutationsFiles files discoveries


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

    // Time file parsing
    let parseSw = Stopwatch.StartNew()
    let source = File.ReadAllText(file)

    let parsingOptions =
        { FSharpParsingOptions.Default with
            SourceFiles = [| file |] }

    let checker = FSharpChecker.Create()
    
    let parseResult =
        checker.ParseFile(
            file,
            FSharp.Compiler.Text.SourceText.ofString source,
            parsingOptions)
        |> Async.RunSynchronously
    stopAndRecord collector "parse file" parseSw |> ignore

    let checkResults = typeCheckFile checker file source

    // Time candidate discovery
    let candidatesSw = Stopwatch.StartNew()
    let candidates =
        findMutationCandidatesWithSemanticCheck discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parseResult.ParseTree checkResults
        |> List.map (enrich allowedCustomMutations)
    stopAndRecord collector "find candidates" candidatesSw |> ignore

    let fileName = Path.GetFileName file
    printColor ConsoleColor.DarkGray $"mutating {fileName}: {List.length candidates} candidates found"

    // Time file copy
    let copySw = Stopwatch.StartNew()
    let workFile = copyFileToWorkFolder file solutionRoot workFolder
    stopAndRecord collector "copy file" copySw |> ignore

    let results =
        candidates
        |> List.map (fun candidate ->
            // Apply mutation to the COPY in the work folder
            let workCandidate = { candidate with File = workFile }

            // Time apply mutation
            let applySw = Stopwatch.StartNew()
            applyMutation workCandidate
            stopAndRecord collector "apply mutation" applySw |> ignore

            // Print prefix before testing
            onTestPrefix (candidate.Range.StartLine, string candidate.Kind)
            // Time test execution
            let testSw : Stopwatch = Stopwatch.StartNew()
            let testOutcome = test workTestPrj solutionRoot timeoutSeconds splitMode (Some collector)
            testSw.Stop()
            onTestSuffix (testOutcome, testSw)
            let outcome = mutationOutcomeFromTestRunnerOutcome candidate.SurvivorInterpretation testOutcome

            // Time restore file
            let restoreSw = Stopwatch.StartNew()
            restoreFile file workFile
            stopAndRecord collector "restore file" restoreSw |> ignore

            createMutationResult candidate source outcome
        )

    results
*)
    
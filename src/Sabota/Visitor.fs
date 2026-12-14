module Sabota.Visitor

open FSharp.Compiler.Syntax
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text

open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.SyntaxOperator

// TODO danlup after prototyping refactor out with a proper algorithm. On top of that is getting worst after unionDiscovery
// for DU custom mutation support is missing the real AST checked-symbol filtering so at the end of this we need a proper refactor no question
// 
type private SourceRangeKey =
    { StartLine: int
      StartColumn: int
      EndLine: int
      EndColumn: int }

type private CandidateForExpressionResult =
    { CandidateRange: range option
      ProcessedFunctionRanges: Set<SourceRangeKey> }

type private CandidateDiscoveryContext =
    { DiscoveredUnionCases: DiscoveredUnionCase list
      AllowedCustomMutations: Map<string, MutationDefinition>
      AllowedBuiltInCategories: MutationCategory list
      SemanticCheckResults: FSharpCheckFileResults option
      SourceLines: string array
      File: string
      UnionCaseDeclarationRanges: range list
      mutable NextId: MutationId
      mutable Candidates: MutationCandidate list
      mutable ProcessedFunctionRanges: Set<SourceRangeKey> }

let private rangeKey (r: range) =
    { StartLine = r.StartLine
      StartColumn = r.StartColumn
      EndLine = r.EndLine
      EndColumn = r.EndColumn }

let rec private tryGetIdentifier (expr: SynExpr) =
    match expr with
    | SynExpr.Ident ident -> Some ([ ident.idText ], ident.idRange)
    | SynExpr.LongIdent(longDotId = synLongIdent; range = r) ->
        Some (synLongIdent.LongIdent |> List.map _.idText, r)
    | SynExpr.Paren(expr = innerExpr) -> tryGetIdentifier innerExpr
    | _ -> None

let private matchingUnionCases (discoveredUnionCases: DiscoveredUnionCase list) (configuredName: string) =
    discoveredUnionCases
    |> List.filter (fun unionCase ->
        configuredName = unionCase.Name || configuredName = unionCase.Original)

let private scopeContains (moduleScope: string list) (unionCaseScope: string) =
    let moduleScopeName = String.concat "." moduleScope
    unionCaseScope = ""
    || moduleScopeName = unionCaseScope
    || moduleScopeName.StartsWith(unionCaseScope + ".", System.StringComparison.Ordinal)

let private closestVisibleUnionCaseScope (discoveredUnionCases: DiscoveredUnionCase list) (moduleScope: string list) (caseName: string) =
    discoveredUnionCases
    |> List.filter (fun unionCase -> unionCase.Original = caseName && scopeContains moduleScope unionCase.ScopeName)
    |> List.map _.ScopeName
    |> List.distinct
    |> List.sortByDescending (fun scope -> scope.Split('.', System.StringSplitOptions.RemoveEmptyEntries).Length)
    |> List.tryHead

let private splitConfiguredName (configuredName: string) =
    configuredName.Split('.', System.StringSplitOptions.RemoveEmptyEntries) |> Array.toList

let private mutationScopeMatches (discoveredUnionCases: DiscoveredUnionCase list) (moduleScope: string list) (definition: MutationDefinition) =
    let qualifiedName =
        if definition.Original.Contains('.') then definition.Original
        else definition.Replacement
    let originalCaseName = splitConfiguredName definition.Original |> List.last
    let closestScope = closestVisibleUnionCaseScope discoveredUnionCases moduleScope originalCaseName

    matchingUnionCases discoveredUnionCases qualifiedName
    |> List.exists (fun unionCase -> Some unionCase.ScopeName = closestScope)

let private identifierMatches (discoveredUnionCases: DiscoveredUnionCase list) (moduleScope: string list) (definition: MutationDefinition) (names: string list) =
    let configuredNames = splitConfiguredName definition.Original
    let isExactMatch = configuredNames = names
    let isQualifiedSuffixMatch =
        configuredNames.Length > names.Length
        && List.skip (configuredNames.Length - names.Length) configuredNames = names
    let hasQualifiedMutationName = definition.Original.Contains('.') || definition.Replacement.Contains('.')
    let mutationNameLength =
        max (splitConfiguredName definition.Original).Length (splitConfiguredName definition.Replacement).Length
    let isSourceNameShorterThanMutation = names.Length < mutationNameLength

    if not (isExactMatch || isQualifiedSuffixMatch) then
        false
    elif hasQualifiedMutationName && isSourceNameShorterThanMutation then
        mutationScopeMatches discoveredUnionCases moduleScope definition
    else
        true

let private addCandidateForExpression (discoveredUnionCases: DiscoveredUnionCase list) (moduleScope: string list) (name: string) (definition: MutationDefinition) (hasMatchingDuPayloadTypes: bool) (processedFunctionRanges: Set<SourceRangeKey>) (expr: SynExpr) : CandidateForExpressionResult =
    match expr with
    | SynExpr.App(funcExpr = funcExpr; range = r) ->
        match tryGetIdentifier funcExpr with
        | Some (names, functionRange) when identifierMatches discoveredUnionCases moduleScope definition names ->
            let candidateRange =
                if hasMatchingDuPayloadTypes then functionRange
                else r
            { CandidateRange = Some candidateRange
              ProcessedFunctionRanges = processedFunctionRanges.Add(rangeKey functionRange) }
        | _ ->
            { CandidateRange = None
              ProcessedFunctionRanges = processedFunctionRanges }
    | SynExpr.Ident ident ->
        let r = ident.idRange
        if not (processedFunctionRanges.Contains(rangeKey r))
           && identifierMatches discoveredUnionCases moduleScope definition [ ident.idText ] then
            { CandidateRange = Some r
              ProcessedFunctionRanges = processedFunctionRanges }
        else
            { CandidateRange = None
              ProcessedFunctionRanges = processedFunctionRanges }
    | SynExpr.LongIdent(longDotId = synLongIdent; range = r) ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        if not (processedFunctionRanges.Contains(rangeKey r))
           && identifierMatches discoveredUnionCases moduleScope definition names then
            { CandidateRange = Some r
              ProcessedFunctionRanges = processedFunctionRanges }
        else
            { CandidateRange = None
              ProcessedFunctionRanges = processedFunctionRanges }
    | _ ->
        { CandidateRange = None
          ProcessedFunctionRanges = processedFunctionRanges }

let private hasMatchingPayloadTypes (discoveredUnionCases: DiscoveredUnionCase list) (originalName: string) (replacementName: string) =
    let originalCases = matchingUnionCases discoveredUnionCases originalName
    let replacementCases = matchingUnionCases discoveredUnionCases replacementName

    originalCases
    |> List.exists (fun originalCase ->
        Option.isSome originalCase.PayloadTypes
        && (replacementCases
            |> List.exists (fun replacementCase ->
                originalCase.UnionTypeName = replacementCase.UnionTypeName
                && originalCase.PayloadTypes = replacementCase.PayloadTypes)))

let private notTheSameUnion (originalCases: DiscoveredUnionCase list) (replacementCases: DiscoveredUnionCase list) =
    let unionNames cases = cases |> List.map _.UnionTypeName |> List.distinct
    let originalUnionNames = unionNames originalCases
    let replacementUnionNames = unionNames replacementCases

    originalUnionNames.Length <> 1 || originalUnionNames <> replacementUnionNames

let private sameUnionAndSamePayload (originalCase: DiscoveredUnionCase) (replacementCase: DiscoveredUnionCase) =
    originalCase.UnionTypeName = replacementCase.UnionTypeName
    && originalCase.PayloadTypes = replacementCase.PayloadTypes

let private hasAmbiguousUnqualifiedName (configuredName: string) (cases: DiscoveredUnionCase list) =
    not (configuredName.Contains('.'))
    && (cases |> List.map _.UnionTypeName |> List.distinct |> List.length) > 1

let private canIdentifyPatternCase (discoveredUnionCases: DiscoveredUnionCase list) (names: string list) =
    match names with
    | [ caseName ] ->
        let unionTypeCount =
            discoveredUnionCases
            |> List.filter (fun unionCase -> unionCase.Original = caseName)
            |> List.map _.UnionTypeName
            |> List.distinct
            |> List.length

        unionTypeCount <= 1
    | _ -> true

let private isSameTypeUnionAndPayloadCase (discoveredUnionCases: DiscoveredUnionCase list) (definition: MutationDefinition) =
    let originalCases = matchingUnionCases discoveredUnionCases definition.Original
    let replacementCases = matchingUnionCases discoveredUnionCases definition.Replacement
    let hasCompatibleCasePair =
        originalCases
        |> List.exists (fun originalCase ->
            replacementCases
            |> List.exists (sameUnionAndSamePayload originalCase))

    if not hasCompatibleCasePair then
        false
    elif notTheSameUnion originalCases replacementCases then
        hasAmbiguousUnqualifiedName definition.Original originalCases
        || hasAmbiguousUnqualifiedName definition.Replacement replacementCases
    else
        true

let private matchingCustomUnionTypeName (discoveredUnionCases: DiscoveredUnionCase list) (definition: MutationDefinition) =
    let originalCases = matchingUnionCases discoveredUnionCases definition.Original
    let replacementCases = matchingUnionCases discoveredUnionCases definition.Replacement

    let unionTypeNames =
        [ for originalCase in originalCases do
              for replacementCase in replacementCases do
                  if sameUnionAndSamePayload originalCase replacementCase then
                      yield originalCase.UnionTypeName ]
        |> List.distinct

    match unionTypeNames with
    | [ unionTypeName ] -> Some unionTypeName
    | _ -> None

let private tryGetResolvedCustomUnionTypeName (context: CandidateDiscoveryContext) (definition: MutationDefinition) (candidateRange: range) =
    match context.SemanticCheckResults with
    | Some checkResults when candidateRange.StartLine >= 1 && candidateRange.StartLine <= context.SourceLines.Length ->
        let lineText = context.SourceLines[candidateRange.StartLine - 1]
        let caseName = splitConfiguredName definition.Original |> List.last
        let namesToTry = [ splitConfiguredName definition.Original; [ caseName ] ] |> List.distinct
        let columns =
            [ candidateRange.StartColumn + caseName.Length
              candidateRange.EndColumn
              candidateRange.StartColumn ]
            |> List.distinct

        let resolvedUnionTypeName =
            columns
            |> List.tryPick (fun column ->
                namesToTry
                |> List.tryPick (fun names -> checkResults.GetSymbolUseAtLocation(candidateRange.StartLine, column, lineText, names)))
            |> Option.bind (fun symbolUse ->
                match symbolUse.Symbol with
                | :? FSharpUnionCase as unionCase -> Some unionCase.DeclaringEntity.FullName
                | _ -> None)

        let originalCases = matchingUnionCases context.DiscoveredUnionCases definition.Original
        let replacementCases = matchingUnionCases context.DiscoveredUnionCases definition.Replacement
        let compatibleUnionTypeNames =
            [ for originalCase in originalCases do
                  for replacementCase in replacementCases do
                      if sameUnionAndSamePayload originalCase replacementCase then
                          yield originalCase.UnionTypeName ]
            |> List.distinct

        resolvedUnionTypeName
        |> Option.filter (fun unionTypeName -> List.contains unionTypeName compatibleUnionTypeNames)
    | _ -> None

let private customUnionTypeNameAtRange (context: CandidateDiscoveryContext) (definition: MutationDefinition) (candidateRange: range) =
    tryGetResolvedCustomUnionTypeName context definition candidateRange
    |> Option.orElseWith (fun () -> matchingCustomUnionTypeName context.DiscoveredUnionCases definition)

let private replacementNameForSource (discoveredUnionCases: DiscoveredUnionCase list) (moduleScope: string list) (definition: MutationDefinition) =
    if not (definition.Replacement.Contains('.')) then
        definition.Replacement
    else
        let originalCases = matchingUnionCases discoveredUnionCases definition.Original
        let replacementCases = matchingUnionCases discoveredUnionCases definition.Replacement

        let relativeNameForUnionCase (unionCase: DiscoveredUnionCase) =
            let targetScope = splitConfiguredName unionCase.ScopeName
            let rec commonScopeLength sourceScope targetScope =
                match sourceScope, targetScope with
                | sourcePart :: remainingSource, targetPart :: remainingTarget when sourcePart = targetPart ->
                    1 + commonScopeLength remainingSource remainingTarget
                | _ -> 0

            let commonScopeLength = commonScopeLength moduleScope targetScope
            let typeName = splitConfiguredName unionCase.UnionTypeName
            let typePath =
                if targetScope.Length <= typeName.Length
                   && List.take targetScope.Length typeName = targetScope then
                    List.skip targetScope.Length typeName
                else
                    typeName
            let relativeScope = List.skip commonScopeLength targetScope
            String.concat "." (relativeScope @ typePath @ [ unionCase.Original ])

        replacementCases
        |> List.tryFind (fun replacementCase ->
            originalCases
            |> List.exists (fun originalCase -> sameUnionAndSamePayload originalCase replacementCase))
        |> Option.map relativeNameForUnionCase
        |> Option.defaultValue definition.Replacement

let private addCandidate (context: CandidateDiscoveryContext) (kind: MutationKind) (r: range) (replacement: string option) (instrumentationRange: range option) (customMatchClauseContext: CustomMatchClauseContext option) (customUnionTypeName: string option) =
    let isUnionCaseDeclaration =
        match kind with
        | MutationKind.Custom _ -> context.UnionCaseDeclarationRanges |> List.exists (rangesOverlap r)
        | _ -> false

    if not isUnionCaseDeclaration then
        let candidate =
            { Id = context.NextId
              Kind = kind
              File = context.File
              Range = r
              InstrumentationRange = instrumentationRange
              CustomMatchClauseContext = customMatchClauseContext
              CustomUnionTypeName = customUnionTypeName
              Original = ""
              Replacement = Option.defaultValue "" replacement
              SurvivorInterpretation = "" }

        context.NextId <- context.NextId + 1
        context.Candidates <- candidate :: context.Candidates

let private addCustomCandidate (context: CandidateDiscoveryContext) name replacement customUnionTypeName customMatchClauseContext range =
    addCandidate context (MutationKind.Custom name) range (Some replacement) None customMatchClauseContext customUnionTypeName

let private addBuiltInCandidateWithInstrumentationRange (context: CandidateDiscoveryContext) kind range instrumentationRange =
    let mutationKind = BuiltIn kind
    if context.AllowedBuiltInCategories |> List.contains (getCategory mutationKind) then
        addCandidate context mutationKind range None instrumentationRange None None

let private addBuiltInCandidate (context: CandidateDiscoveryContext) kind range =
    addBuiltInCandidateWithInstrumentationRange context kind range None

let private tryGetArithmeticSymbolUse (context: CandidateDiscoveryContext) (names: string list) (operatorRange: range) =
    match context.SemanticCheckResults with
    | None -> None
    | Some checkResults when operatorRange.StartLine <= context.SourceLines.Length ->
        let lineText = context.SourceLines[operatorRange.StartLine - 1]
        let namesToTry = operatorNameAlternatives names
        let columns = [ operatorRange.EndColumn; operatorRange.StartColumn + 1; operatorRange.StartColumn ] |> List.distinct

        columns
        |> List.tryPick (fun column ->
            namesToTry
            |> List.tryPick (fun names -> checkResults.GetSymbolUseAtLocation(operatorRange.StartLine, column, lineText, names)))
    | Some _ -> None

let private arithmeticUseIsEligible (context: CandidateDiscoveryContext) (names: string list) (operatorRange: range) =
    match context.SemanticCheckResults with
    | None -> true
    | Some _ ->
        match tryGetArithmeticSymbolUse context names operatorRange with
        | Some symbolUse ->
            let isEligible =
                arithmeticOperatorNames.Contains(symbolUse.Symbol.DisplayName)
                && not (List.isEmpty symbolUse.GenericArguments)
                && symbolUse.GenericArguments |> List.forall (snd >> isArithmeticType)

            isEligible
        | None ->
            eprintfn
                "Unable to resolve arithmetic operator in %s at %d:%d; excluding this candidate. Ensure the source's dependencies are available during type checking."
                context.File
                operatorRange.StartLine
                operatorRange.StartColumn
            false

let private addArithmeticCandidate (context: CandidateDiscoveryContext) (names: string list) kind range instrumentationRange =
    if arithmeticUseIsEligible context names range then
        addBuiltInCandidateWithInstrumentationRange context kind range instrumentationRange

let private tryAddCustomCandidate (context: CandidateDiscoveryContext) (moduleScope: string list) name (definition: MutationDefinition) (expr: SynExpr) =
    if isSameTypeUnionAndPayloadCase context.DiscoveredUnionCases definition then
        let hasMatchingDuPayloadTypes =
            hasMatchingPayloadTypes context.DiscoveredUnionCases definition.Original definition.Replacement

        let result =
            addCandidateForExpression context.DiscoveredUnionCases moduleScope name definition hasMatchingDuPayloadTypes context.ProcessedFunctionRanges expr

        context.ProcessedFunctionRanges <- result.ProcessedFunctionRanges
        result.CandidateRange
        |> Option.iter (fun candidateRange ->
            let customUnionTypeName = customUnionTypeNameAtRange context definition candidateRange
            addCustomCandidate
                context
                name
                (replacementNameForSource context.DiscoveredUnionCases moduleScope definition)
                customUnionTypeName
                None
                candidateRange)

let private checkIdent (context: CandidateDiscoveryContext) (names: string list) (r: range) (instrumentationRange: range option) =
    match names with
    | [ "op_Equality" ] | _ :: [ "op_Equality" ] | [ "=" ] -> addBuiltInCandidateWithInstrumentationRange context EqualityToInequality r instrumentationRange
    | [ "op_Inequality" ] | _ :: [ "op_Inequality" ] | [ "<>" ] -> addBuiltInCandidateWithInstrumentationRange context InequalityToEquality r instrumentationRange
    | [ "op_GreaterThan" ] | _ :: [ "op_GreaterThan" ] | [ ">" ] ->
        addBuiltInCandidateWithInstrumentationRange context GreaterToGreaterOrEqual r instrumentationRange
        addBuiltInCandidateWithInstrumentationRange context GreaterToLess r instrumentationRange
        addBuiltInCandidateWithInstrumentationRange context GreaterToLessOrEqual r instrumentationRange
    | [ "op_GreaterThanOrEqual" ] | _ :: [ "op_GreaterThanOrEqual" ] | [ ">=" ] ->
        addBuiltInCandidateWithInstrumentationRange context GreaterOrEqualToGreater r instrumentationRange
    | [ "op_LessThan" ] | _ :: [ "op_LessThan" ] | [ "<" ] ->
        addBuiltInCandidateWithInstrumentationRange context LessToLessOrEqual r instrumentationRange
        addBuiltInCandidateWithInstrumentationRange context LessToGreater r instrumentationRange
        addBuiltInCandidateWithInstrumentationRange context LessToGreaterOrEqual r instrumentationRange
    | [ "op_LessThanOrEqual" ] | _ :: [ "op_LessThanOrEqual" ] | [ "<=" ] ->
        addBuiltInCandidateWithInstrumentationRange context LessOrEqualToLess r instrumentationRange
    | [ "op_Addition" ] | _ :: [ "op_Addition" ] | [ "+" ] -> addArithmeticCandidate context names PlusToMinus r instrumentationRange
    | [ "op_Subtraction" ] | _ :: [ "op_Subtraction" ] | [ "-" ] -> addArithmeticCandidate context names MinusToPlus r instrumentationRange
    | [ "op_Multiply" ] | _ :: [ "op_Multiply" ] | [ "*" ] -> addArithmeticCandidate context names TimesToDivide r instrumentationRange
    | [ "op_Divide" ] | _ :: [ "op_Divide" ] | [ "op_Division" ] | _ :: [ "op_Division" ] | [ "/" ] -> addArithmeticCandidate context names DivideToTimes r instrumentationRange
    | [ "op_BooleanAnd" ] | _ :: [ "op_BooleanAnd" ] | [ "&&" ] -> addBuiltInCandidateWithInstrumentationRange context AndToOr r instrumentationRange
    | [ "op_BooleanOr" ] | _ :: [ "op_BooleanOr" ] | [ "||" ] -> addBuiltInCandidateWithInstrumentationRange context OrToAnd r instrumentationRange
    | [ "true" ] -> addBuiltInCandidate context TrueToFalse r
    | [ "false" ] -> addBuiltInCandidate context FalseToTrue r
    | _ -> ()

let private isSomeIdent (expr: SynExpr) : bool =
    match expr with
    | SynExpr.Ident(ident) -> ident.idText = "Some"
    | SynExpr.LongIdent(longDotId = synLongIdent) ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        match names with
        | [ "Some" ] -> true
        | _ :: [ "Some" ] -> true
        | _ -> false
    | _ -> false

let private isNotIdent (expr: SynExpr) : bool =
    match expr with
    | SynExpr.Ident(ident) -> ident.idText = "not"
    | SynExpr.LongIdent(longDotId = synLongIdent) ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        match names with
        | [ "not" ] -> true
        | _ :: [ "not" ] -> true
        | _ -> false
    | _ -> false

let private addCustomCandidatesForExpression (context: CandidateDiscoveryContext) (moduleScope: string list) (expr: SynExpr) =
    context.AllowedCustomMutations
    |> Map.iter (fun name definition -> tryAddCustomCandidate context moduleScope name definition expr)

let private rangeForLongIdent (synLongIdent: SynLongIdent) =
    match synLongIdent.LongIdent with
    | [] -> synLongIdent.Range
    | identifiers ->
        let first = List.head identifiers
        let last = List.last identifiers
        Range.mkRange first.idRange.FileName first.idRange.Start last.idRange.End

let private tryAddCustomCandidateForPattern (context: CandidateDiscoveryContext) (moduleScope: string list) name (definition: MutationDefinition) (names: string list) (matchClauseContext: CustomMatchClauseContext option) (r: range) =
    if canIdentifyPatternCase context.DiscoveredUnionCases names
       && identifierMatches context.DiscoveredUnionCases moduleScope definition names
       && isSameTypeUnionAndPayloadCase context.DiscoveredUnionCases definition then
        let customUnionTypeName = customUnionTypeNameAtRange context definition r
        addCustomCandidate
            context
            name
            (replacementNameForSource context.DiscoveredUnionCases moduleScope definition)
            customUnionTypeName
            matchClauseContext
            r

let rec private visitPattern (context: CandidateDiscoveryContext) (moduleScope: string list) (matchClauseContext: CustomMatchClauseContext option) (pattern: SynPat) =
    match pattern with
    | SynPat.LongIdent(longDotId = synLongIdent; argPats = argPats) as casePattern ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        let nameRange = rangeForLongIdent synLongIdent
        let candidateMatchClauseContext =
            match matchClauseContext with
            | Some clauseContext ->
                Some
                    { clauseContext with
                        CasePatternRange = casePattern.Range
                        IsNullaryCase = List.isEmpty argPats.Patterns
                        PayloadPatternCount = List.length argPats.Patterns }
            | None -> None

        context.AllowedCustomMutations
        |> Map.iter (fun name definition -> tryAddCustomCandidateForPattern context moduleScope name definition names candidateMatchClauseContext nameRange)

        argPats.Patterns |> List.iter (visitPattern context moduleScope matchClauseContext)
    | SynPat.ArrayOrList(elementPats = patterns)
    | SynPat.Tuple(elementPats = patterns)
    | SynPat.Ands(pats = patterns) ->
        patterns |> List.iter (visitPattern context moduleScope matchClauseContext)
    | SynPat.Paren(pat = pattern)
    | SynPat.Typed(pat = pattern)
    | SynPat.Attrib(pat = pattern) ->
        visitPattern context moduleScope matchClauseContext pattern
    | SynPat.Or(lhsPat = left; rhsPat = right)
    | SynPat.ListCons(lhsPat = left; rhsPat = right)
    | SynPat.As(lhsPat = left; rhsPat = right) ->
        visitPattern context moduleScope matchClauseContext left
        visitPattern context moduleScope matchClauseContext right
    | SynPat.Record(fieldPats = fields) ->
        fields |> List.iter (fun field -> visitPattern context moduleScope matchClauseContext field.Pattern)
    | _ -> ()

let private tryGetComparisonRange (expr: SynExpr) =
    let operatorExpression, comparisonRange =
        match expr with
        | SynExpr.App(isInfix = true; funcExpr = operatorExpression; range = comparisonRange) ->
            Some operatorExpression, Some comparisonRange
        | SynExpr.App(funcExpr = SynExpr.App(funcExpr = operatorExpression); range = comparisonRange) ->
            Some operatorExpression, Some comparisonRange
        | _ -> None, None

    match operatorExpression, comparisonRange with
    | Some operatorExpression, Some comparisonRange ->
        match tryGetIdentifier operatorExpression with
        | Some (names, _) when isComparisonOperator names -> Some comparisonRange
        | _ -> None
    | _ -> None

let rec private tryGetAppliedIdentifier (expr: SynExpr) =
    match expr with
    | SynExpr.App(funcExpr = funcExpr) -> tryGetAppliedIdentifier funcExpr
    | SynExpr.Paren(expr = innerExpr) -> tryGetAppliedIdentifier innerExpr
    | _ -> tryGetIdentifier expr

let private tryGetArithmeticRange (expr: SynExpr) =
    match expr with
    | SynExpr.App(funcExpr = funcExpr; range = expressionRange) ->
        match tryGetAppliedIdentifier funcExpr with
        | Some (names, _) when isArithmeticOperator names -> Some expressionRange
        | _ -> None
    | _ -> None

let private tryGetConditionalRange (expr: SynExpr) =
    match expr with
    | SynExpr.App(funcExpr = funcExpr; range = expressionRange) ->
        match tryGetAppliedIdentifier funcExpr with
        | Some (names, _) when isConditionalOperator names -> Some expressionRange
        | _ -> None
    | _ -> None

let private discoverCandidates (context: CandidateDiscoveryContext) (moduleScope: string list) (instrumentationRange: range option) (expr: SynExpr) =
    match expr with
    | SynExpr.App(funcExpr = f; range = r) ->
        if isSomeIdent f then addBuiltInCandidate context SomeToNone r
        addCustomCandidatesForExpression context moduleScope expr
    | SynExpr.LongIdent(longDotId = synLongIdent; range = m) ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        checkIdent context names m instrumentationRange
        addCustomCandidatesForExpression context moduleScope expr
    | SynExpr.Ident(ident) ->
        checkIdent context [ ident.idText ] ident.idRange instrumentationRange
        addCustomCandidatesForExpression context moduleScope expr
    | SynExpr.Const(constant = SynConst.Bool(true); range = r) -> addBuiltInCandidate context TrueToFalse r
    | SynExpr.Const(constant = SynConst.Bool(false); range = r) -> addBuiltInCandidate context FalseToTrue r
    | SynExpr.ArrayOrListComputed(isArray = false; range = r) -> addBuiltInCandidate context ReturnListValueToEmpty r
    | SynExpr.IfThenElse(ifExpr = condition) ->
        match condition with
        | SynExpr.App(funcExpr = f; range = r) when isNotIdent f ->
            addBuiltInCandidate context NotConditionToCondition r
        | _ ->
            addBuiltInCandidate context ConditionToNotCondition condition.Range
    | _ -> ()

let private expressionsInBinding (SynBinding(expr = expr)) =
    [ expr ]

let private children (expr: SynExpr) : SynExpr list =
    match expr with
    | SynExpr.AnonRecd(copyInfo = copyInfo; recordFields = fields) ->
        (copyInfo |> Option.map fst |> Option.toList) @ (fields |> List.map (fun (_, _, e) -> e))
    | SynExpr.Paren(expr = e)
    | SynExpr.Quote(quotedExpr = e)
    | SynExpr.Typed(expr = e)
    | SynExpr.New(expr = e)
    | SynExpr.ArrayOrListComputed(expr = e)
    | SynExpr.ComputationExpr(expr = e)
    | SynExpr.Lambda(body = e)
    | SynExpr.Do(expr = e)
    | SynExpr.DoBang(expr = e)
    | SynExpr.Lazy(expr = e)
    | SynExpr.LongIdentSet(expr = e)
    | SynExpr.DotGet(expr = e)
    | SynExpr.IndexFromEnd(expr = e)
    | SynExpr.Fixed(expr = e)
    | SynExpr.TypeTest(expr = e)
    | SynExpr.Upcast(expr = e)
    | SynExpr.Downcast(expr = e)
    | SynExpr.InferredUpcast(expr = e)
    | SynExpr.InferredDowncast(expr = e)
    | SynExpr.AddressOf(expr = e)
    | SynExpr.TraitCall(argExpr = e)
    | SynExpr.YieldOrReturn(expr = e)
    | SynExpr.DebugPoint(innerExpr = e) -> [ e ]
    | SynExpr.Tuple(exprs = exprs)
    | SynExpr.ArrayOrList(exprs = exprs) -> exprs
    | SynExpr.Record(copyInfo = copyInfo; recordFields = fields) ->
        let copyExpression = copyInfo |> Option.map fst |> Option.toList
        let fieldExpressions =
            fields
            |> List.choose (fun synRecordField ->
                match synRecordField with
                | SynExprRecordField(expr = Some e) -> Some e
                | _ -> None)
        copyExpression @ fieldExpressions
    | SynExpr.While(whileExpr = e1; doExpr = e2)
    | SynExpr.WhileBang(whileExpr = e1; doExpr = e2) ->
        [ e1; e2 ]
    | SynExpr.For(identBody = e1; toBody = e2; doBody = e3) ->
        [ e1; e2; e3 ]
    | SynExpr.ForEach(enumExpr = e1; bodyExpr = e2) ->
        [ e1; e2 ]
    | SynExpr.LetOrUse(synLetOrUse) ->
        (synLetOrUse.Bindings |> List.collect expressionsInBinding) @ [ synLetOrUse.Body ]
    | SynExpr.TryFinally(tryExpr = e1; finallyExpr = e2) ->
        [ e1; e2 ]
    | SynExpr.Sequential(expr1 = e1; expr2 = e2) ->
        [ e1; e2 ]
    | SynExpr.IfThenElse(ifExpr = e1; thenExpr = e2; elseExpr = e3Opt) ->
        [ e1; e2 ] @ (e3Opt |> Option.toList)
    | SynExpr.DotSet(targetExpr = e1; rhsExpr = e2)
    | SynExpr.Set(targetExpr = e1; rhsExpr = e2)
    | SynExpr.JoinIn(lhsExpr = e1; rhsExpr = e2)
    | SynExpr.App(funcExpr = e1; argExpr = e2)
    | SynExpr.Dynamic(funcExpr = e1; argExpr = e2) ->
        [ e1; e2 ]
    | SynExpr.DotIndexedGet(objectExpr = e; indexArgs = idx) ->
        [ e; idx ]
    | SynExpr.DotIndexedSet(objectExpr = e1; indexArgs = idx; valueExpr = e2) ->
        [ e1; idx; e2 ]
    | SynExpr.IndexRange(expr1 = e1; expr2 = e2) ->
        (e1 |> Option.toList) @ (e2 |> Option.toList)
    | SynExpr.DotNamedIndexedPropertySet(targetExpr = e1; argExpr = e2; rhsExpr = e3) ->
        [ e1; e2; e3 ]
    | SynExpr.InterpolatedString(contents = contents) ->
        contents
        |> List.choose (function
            | SynInterpolatedStringPart.FillExpr(e, _) -> Some e
            | _ -> None)
    | _ -> []

let rec private analyzeExpression (context: CandidateDiscoveryContext) (moduleScope: string list) (expr: SynExpr) =
    analyzeExpressionWithInstrumentationRange context moduleScope None expr

and private analyzeExpressionWithInstrumentationRange (context: CandidateDiscoveryContext) (moduleScope: string list) (instrumentationRange: range option) (expr: SynExpr) =
    discoverCandidates context moduleScope instrumentationRange expr
    match expr with
    | SynExpr.App(funcExpr = funcExpr; argExpr = argExpr) ->
        let isIndexedListAccess =
            match argExpr with
            | SynExpr.ArrayOrListComputed(isArray = false; range = argumentRange) ->
                funcExpr.Range.EndLine = argumentRange.StartLine
                && funcExpr.Range.EndColumn = argumentRange.StartColumn
            | _ -> false
        let operatorInstrumentationRange =
            match instrumentationRange with
            | Some range -> Some range
            | None ->
                match tryGetComparisonRange expr with
                | Some range -> Some range
                | None ->
                    match tryGetArithmeticRange expr with
                    | Some range -> Some range
                    | None -> tryGetConditionalRange expr

        analyzeExpressionWithInstrumentationRange context moduleScope operatorInstrumentationRange funcExpr
        if isIndexedListAccess then
            analyzeIndexedArgument context moduleScope argExpr
        else
            analyzeExpression context moduleScope argExpr
    | SynExpr.DotIndexedGet(objectExpr = objectExpr; indexArgs = indexArgs) ->
        analyzeExpression context moduleScope objectExpr
        analyzeIndexedArgument context moduleScope indexArgs
    | SynExpr.Paren(expr = innerExpr)
    | SynExpr.Typed(expr = innerExpr)
    | SynExpr.DebugPoint(innerExpr = innerExpr) when Option.isSome instrumentationRange ->
        analyzeExpressionWithInstrumentationRange context moduleScope instrumentationRange innerExpr
    | SynExpr.MatchLambda(matchClauses = clauses) -> clauses |> List.iter (visitMatchClause context moduleScope)
    | SynExpr.Match(expr = e; clauses = clauses)
    | SynExpr.MatchBang(expr = e; clauses = clauses) ->
        analyzeExpression context moduleScope e
        clauses |> List.iter (visitMatchClause context moduleScope)
    | SynExpr.TryWith(tryExpr = e; withCases = clauses) ->
        analyzeExpression context moduleScope e
        clauses |> List.iter (visitMatchClause context moduleScope)
    | _ -> children expr |> List.iter (analyzeExpression context moduleScope)

and private analyzeIndexedArgument (context: CandidateDiscoveryContext) (moduleScope: string list) (expr: SynExpr) =
    match expr with
    | SynExpr.ArrayOrListComputed(expr = innerExpr) -> analyzeExpression context moduleScope innerExpr
    | _ -> analyzeExpression context moduleScope expr

and private visitMatchClause (context: CandidateDiscoveryContext) (moduleScope: string list) (SynMatchClause(pat = pattern; whenExpr = whenOpt; resultExpr = e)) =
    let matchClauseContext =
        { PatternRange = pattern.Range
          ResultRange = e.Range
          CasePatternRange = pattern.Range
          GuardRange = whenOpt |> Option.map _.Range
          IsNullaryCase = false
          PayloadPatternCount = 0 }
    visitPattern context moduleScope (Some matchClauseContext) pattern
    whenOpt |> Option.iter (analyzeExpression context moduleScope)
    analyzeExpression context moduleScope e

and private visitBinding (context: CandidateDiscoveryContext) (moduleScope: string list) (SynBinding(expr = e)) =
    analyzeExpression context moduleScope e

and private visitMemberDefn (context: CandidateDiscoveryContext) (moduleScope: string list) (defn: SynMemberDefn) =
    match defn with
    | SynMemberDefn.Member(memberDefn = b) -> visitBinding context moduleScope b
    | SynMemberDefn.LetBindings(bindings = bs; trivia = _) -> bs |> List.iter (visitBinding context moduleScope)
    | SynMemberDefn.AutoProperty(synExpr = e) -> analyzeExpression context moduleScope e
    | SynMemberDefn.Interface(members = Some ms) -> ms |> List.iter (visitMemberDefn context moduleScope)
    | SynMemberDefn.NestedType(typeDefn = typeDefn) -> visitTypeDefn context moduleScope typeDefn
    | _ -> ()

and private visitTypeDefn (context: CandidateDiscoveryContext) (moduleScope: string list) (SynTypeDefn(typeRepr = repr; members = members)) =
    members |> List.iter (visitMemberDefn context moduleScope)
    match repr with
    | SynTypeDefnRepr.ObjectModel(members = ms) -> ms |> List.iter (visitMemberDefn context moduleScope)
    | _ -> ()

and private visitDecl (context: CandidateDiscoveryContext) (moduleScope: string list) (decl: SynModuleDecl) =
    match decl with
    | SynModuleDecl.Let(bindings = bs; trivia = _) -> bs |> List.iter (visitBinding context moduleScope)
    | SynModuleDecl.Expr(expr = e) -> analyzeExpression context moduleScope e
    | SynModuleDecl.NestedModule(moduleInfo = SynComponentInfo(longId = moduleLongId); decls = decls) ->
        let nestedScope = moduleLongId |> List.map _.idText |> UnionDiscovery.appendModulePath moduleScope
        decls |> List.iter (visitDecl context nestedScope)
    | SynModuleDecl.Types(typeDefns = typeDefns) -> typeDefns |> List.iter (visitTypeDefn context moduleScope)
    | _ -> ()

and private visitModule (context: CandidateDiscoveryContext) (SynModuleOrNamespace(longId = moduleLongId; kind = kind; decls = decls)) =
    let moduleScope =
        match kind with
        | SynModuleOrNamespaceKind.NamedModule
        | SynModuleOrNamespaceKind.DeclaredNamespace -> moduleLongId |> List.map _.idText
        | SynModuleOrNamespaceKind.AnonModule
        | SynModuleOrNamespaceKind.GlobalNamespace -> []

    decls |> List.iter (visitDecl context moduleScope)

let private visitParsedInput (context: CandidateDiscoveryContext) (parsedInput: ParsedInput) =
    match parsedInput with
    | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) -> modules |> List.iter (visitModule context)
    | ParsedInput.SigFile _ -> ()

let findMutationCandidatesWithSemanticCheck (discoveredUnionCases: DiscoveredUnionCase list) (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (source: string) (parsedInput: ParsedInput) (checkResults: FSharpCheckFileResults option) : MutationCandidate list =
    let context =
        { DiscoveredUnionCases = discoveredUnionCases
          AllowedCustomMutations = allowedCustomMutations
          AllowedBuiltInCategories = allowedBuiltInCategories
          SemanticCheckResults = checkResults
          SourceLines = source.Split('\n')
          File = file
          UnionCaseDeclarationRanges = UnionDiscovery.unionCaseDeclarationRangesInParsedInput parsedInput
          NextId = 1
          Candidates = []
          ProcessedFunctionRanges = Set.empty }

    visitParsedInput context parsedInput
    List.rev context.Candidates

let findMutationCandidatesWithSource (discoveredUnionCases: DiscoveredUnionCase list) (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (source: string) (parsedInput: ParsedInput) : MutationCandidate list =
    findMutationCandidatesWithSemanticCheck discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput None

let findMutationCandidates (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let source =
        if System.IO.File.Exists(file) then System.IO.File.ReadAllText(file)
        else ""

    let discoveredUnionCases = UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput
    findMutationCandidatesWithSource discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput
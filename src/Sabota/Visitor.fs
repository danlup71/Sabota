module Sabota.Visitor

open FSharp.Compiler.Syntax
open FSharp.Compiler.Text

open Sabota.MutationCandidates
open Sabota.MutationTypes

// TODO danlup after prototyping refactor out with a proper algorithm. On top of that is getting worst after unionDiscovery
// for DU custom mutation support is missing the real AST checked-symbol filtering so at the end of this we need a proper refactor no question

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

let private identifierMatches (configuredName: string) (names: string list) =
    let configuredNames = configuredName.Split('.', System.StringSplitOptions.RemoveEmptyEntries) |> Array.toList
    configuredNames = names

let private addCandidateForExpression (name: string) (definition: MutationDefinition) (hasMatchingDuPayloadTypes: bool) (processedFunctionRanges: Set<SourceRangeKey>) (expr: SynExpr) : CandidateForExpressionResult =
    match expr with
    | SynExpr.App(funcExpr = funcExpr; range = r) ->
        match tryGetIdentifier funcExpr with
        | Some (names, functionRange) when identifierMatches definition.Original names ->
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
           && identifierMatches definition.Original [ ident.idText ] then
            { CandidateRange = Some r
              ProcessedFunctionRanges = processedFunctionRanges }
        else
            { CandidateRange = None
              ProcessedFunctionRanges = processedFunctionRanges }
    | SynExpr.LongIdent(longDotId = synLongIdent; range = r) ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        if not (processedFunctionRanges.Contains(rangeKey r))
           && identifierMatches definition.Original names then
            { CandidateRange = Some r
              ProcessedFunctionRanges = processedFunctionRanges }
        else
            { CandidateRange = None
              ProcessedFunctionRanges = processedFunctionRanges }
    | _ ->
        { CandidateRange = None
          ProcessedFunctionRanges = processedFunctionRanges }

let private matchingUnionCases (discoveredUnionCases: DiscoveredUnionCase list) (configuredName: string) =
    discoveredUnionCases
    |> List.filter (fun unionCase ->
        configuredName = unionCase.Name || configuredName = unionCase.Original)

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

let private isSameTypeUnionAndPayloadCase (discoveredUnionCases: DiscoveredUnionCase list) (definition: MutationDefinition) =
    let originalCases = matchingUnionCases discoveredUnionCases definition.Original
    let replacementCases = matchingUnionCases discoveredUnionCases definition.Replacement

    if notTheSameUnion originalCases replacementCases then
        false
    else
        originalCases
        |> List.exists (fun originalCase ->
            replacementCases
            |> List.exists (sameUnionAndSamePayload originalCase))

let private positionIsBefore (line, column) (otherLine, otherColumn) =
    line < otherLine || (line = otherLine && column < otherColumn)

let private rangesOverlap (first: range) (second: range) =
    positionIsBefore (first.StartLine, first.StartColumn) (second.EndLine, second.EndColumn)
    && positionIsBefore (second.StartLine, second.StartColumn) (first.EndLine, first.EndColumn)

let private addCandidate (context: CandidateDiscoveryContext) (kind: MutationKind) (r: range) =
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
              Original = ""
              Replacement = ""
              SurvivorInterpretation = "" }

        context.NextId <- context.NextId + 1
        context.Candidates <- candidate :: context.Candidates

let private addBuiltInCandidate (context: CandidateDiscoveryContext) kind range =
    let mutationKind = BuiltIn kind
    if context.AllowedBuiltInCategories |> List.contains (getCategory mutationKind) then
        addCandidate context mutationKind range

let private tryAddCustomCandidate (context: CandidateDiscoveryContext) name (definition: MutationDefinition) (expr: SynExpr) =
    if isSameTypeUnionAndPayloadCase context.DiscoveredUnionCases definition then
        let hasMatchingDuPayloadTypes =
            hasMatchingPayloadTypes context.DiscoveredUnionCases definition.Original definition.Replacement

        let result =
            addCandidateForExpression name definition hasMatchingDuPayloadTypes context.ProcessedFunctionRanges expr

        context.ProcessedFunctionRanges <- result.ProcessedFunctionRanges
        result.CandidateRange
        |> Option.iter (addCandidate context (MutationKind.Custom name))

let private checkIdent (context: CandidateDiscoveryContext) (names: string list) (r: range) =
    match names with
    | [ "op_Equality" ] | _ :: [ "op_Equality" ] | [ "=" ] -> addBuiltInCandidate context EqualityToInequality r
    | [ "op_Inequality" ] | _ :: [ "op_Inequality" ] | [ "<>" ] -> addBuiltInCandidate context InequalityToEquality r
    | [ "op_GreaterThan" ] | _ :: [ "op_GreaterThan" ] | [ ">" ] ->
        addBuiltInCandidate context GreaterToGreaterOrEqual r
        addBuiltInCandidate context GreaterToLess r
        addBuiltInCandidate context GreaterToLessOrEqual r
    | [ "op_GreaterThanOrEqual" ] | _ :: [ "op_GreaterThanOrEqual" ] | [ ">=" ] -> addBuiltInCandidate context GreaterOrEqualToGreater r
    | [ "op_LessThan" ] | _ :: [ "op_LessThan" ] | [ "<" ] ->
        addBuiltInCandidate context LessToLessOrEqual r
        addBuiltInCandidate context LessToGreater r
        addBuiltInCandidate context LessToGreaterOrEqual r
    | [ "op_LessThanOrEqual" ] | _ :: [ "op_LessThanOrEqual" ] | [ "<=" ] -> addBuiltInCandidate context LessOrEqualToLess r
    | [ "op_Addition" ] | _ :: [ "op_Addition" ] | [ "+" ] -> addBuiltInCandidate context PlusToMinus r
    | [ "op_Subtraction" ] | _ :: [ "op_Subtraction" ] | [ "-" ] -> addBuiltInCandidate context MinusToPlus r
    | [ "op_Multiply" ] | _ :: [ "op_Multiply" ] | [ "*" ] -> addBuiltInCandidate context TimesToDivide r
    | [ "op_Divide" ] | _ :: [ "op_Divide" ] | [ "op_Division" ] | _ :: [ "op_Division" ] | [ "/" ] -> addBuiltInCandidate context DivideToTimes r
    | [ "op_BooleanAnd" ] | _ :: [ "op_BooleanAnd" ] | [ "&&" ] -> addBuiltInCandidate context AndToOr r
    | [ "op_BooleanOr" ] | _ :: [ "op_BooleanOr" ] | [ "||" ] -> addBuiltInCandidate context OrToAnd r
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

let private addCustomCandidatesForExpression (context: CandidateDiscoveryContext) (expr: SynExpr) =
    context.AllowedCustomMutations
    |> Map.iter (fun name definition -> tryAddCustomCandidate context name definition expr)

let private addCandidatesForExpression (context: CandidateDiscoveryContext) (expr: SynExpr) =
    match expr with
    | SynExpr.App(funcExpr = f; range = r) ->
        if isSomeIdent f then addBuiltInCandidate context SomeToNone r
        addCustomCandidatesForExpression context expr
    | SynExpr.LongIdent(longDotId = synLongIdent; range = m) ->
        let names = synLongIdent.LongIdent |> List.map _.idText
        checkIdent context names m
        addCustomCandidatesForExpression context expr
    | SynExpr.Ident(ident) ->
        checkIdent context [ ident.idText ] ident.idRange
        addCustomCandidatesForExpression context expr
    | SynExpr.Const(constant = SynConst.Bool(true); range = r) -> addBuiltInCandidate context TrueToFalse r
    | SynExpr.Const(constant = SynConst.Bool(false); range = r) -> addBuiltInCandidate context FalseToTrue r
    | SynExpr.ArrayOrListComputed(isArray = false; range = r) -> addBuiltInCandidate context ReturnListValueToEmpty r
    | _ -> ()

let rec private analyzeExpression (context: CandidateDiscoveryContext) (expr: SynExpr) =
    addCandidatesForExpression context expr
    visitChildren context expr

and private visitChildren (context: CandidateDiscoveryContext) (expr: SynExpr) =
    match expr with
    | SynExpr.AnonRecd(copyInfo = copyInfo; recordFields = fields) ->
        copyInfo |> Option.iter (fun (e, _) -> analyzeExpression context e)
        fields |> List.iter (fun (_, _, e) -> analyzeExpression context e)
    | SynExpr.Paren(expr = e) -> analyzeExpression context e
    | SynExpr.Quote(quotedExpr = e) -> analyzeExpression context e
    | SynExpr.Typed(expr = e) -> analyzeExpression context e
    | SynExpr.Tuple(exprs = exprs) -> exprs |> List.iter (analyzeExpression context)
    | SynExpr.ArrayOrList(exprs = exprs) -> exprs |> List.iter (analyzeExpression context)
    | SynExpr.Record(copyInfo = copyInfo; recordFields = fields) ->
        copyInfo |> Option.iter (fun (e, _) -> analyzeExpression context e)
        fields
        |> List.iter (fun synRecordField ->
            match synRecordField with
            | SynExprRecordField(expr = Some e) -> analyzeExpression context e
            | _ -> ())
    | SynExpr.New(expr = e) -> analyzeExpression context e
    | SynExpr.While(whileExpr = e1; doExpr = e2)
    | SynExpr.WhileBang(whileExpr = e1; doExpr = e2) ->
        analyzeExpression context e1
        analyzeExpression context e2
    | SynExpr.For(identBody = e1; toBody = e2; doBody = e3) ->
        analyzeExpression context e1
        analyzeExpression context e2
        analyzeExpression context e3
    | SynExpr.ForEach(enumExpr = e1; bodyExpr = e2) ->
        analyzeExpression context e1
        analyzeExpression context e2
    | SynExpr.ArrayOrListComputed(expr = e) -> analyzeExpression context e
    | SynExpr.ComputationExpr(expr = e) -> analyzeExpression context e
    | SynExpr.Lambda(body = e) -> analyzeExpression context e
    | SynExpr.MatchLambda(matchClauses = clauses) -> clauses |> List.iter (visitMatchClause context)
    | SynExpr.Match(expr = e; clauses = clauses)
    | SynExpr.MatchBang(expr = e; clauses = clauses) ->
        analyzeExpression context e
        clauses |> List.iter (visitMatchClause context)
    | SynExpr.Do(expr = e)
    | SynExpr.DoBang(expr = e) -> analyzeExpression context e
    | SynExpr.LetOrUse(synLetOrUse) ->
        synLetOrUse.Bindings |> List.iter (visitBinding context)
        analyzeExpression context synLetOrUse.Body
    | SynExpr.TryWith(tryExpr = e1; withCases = clauses) ->
        analyzeExpression context e1
        clauses |> List.iter (visitMatchClause context)
    | SynExpr.TryFinally(tryExpr = e1; finallyExpr = e2) ->
        analyzeExpression context e1
        analyzeExpression context e2
    | SynExpr.Lazy(expr = e) -> analyzeExpression context e
    | SynExpr.Sequential(expr1 = e1; expr2 = e2) ->
        analyzeExpression context e1
        analyzeExpression context e2
    | SynExpr.IfThenElse(ifExpr = e1; thenExpr = e2; elseExpr = e3Opt) ->
        match e1 with
        | SynExpr.App(funcExpr = f; argExpr = arg; range = r) when isNotIdent f ->
            addBuiltInCandidate context NotConditionToCondition r
            analyzeExpression context f
            analyzeExpression context arg
        | _ ->
            addBuiltInCandidate context ConditionToNotCondition e1.Range
            analyzeExpression context e1
        analyzeExpression context e2
        e3Opt |> Option.iter (analyzeExpression context)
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
    | SynExpr.YieldOrReturn(expr = e) -> analyzeExpression context e
    | SynExpr.DotSet(targetExpr = e1; rhsExpr = e2)
    | SynExpr.Set(targetExpr = e1; rhsExpr = e2)
    | SynExpr.JoinIn(lhsExpr = e1; rhsExpr = e2)
    | SynExpr.App(funcExpr = e1; argExpr = e2)
    | SynExpr.Dynamic(funcExpr = e1; argExpr = e2) ->
        analyzeExpression context e1
        analyzeExpression context e2
    | SynExpr.DotIndexedGet(objectExpr = e; indexArgs = idx) ->
        analyzeExpression context e
        analyzeExpression context idx
    | SynExpr.DotIndexedSet(objectExpr = e1; indexArgs = idx; valueExpr = e2) ->
        analyzeExpression context e1
        analyzeExpression context idx
        analyzeExpression context e2
    | SynExpr.IndexRange(expr1 = e1; expr2 = e2) ->
        e1 |> Option.iter (analyzeExpression context)
        e2 |> Option.iter (analyzeExpression context)
    | SynExpr.DotNamedIndexedPropertySet(targetExpr = e1; argExpr = e2; rhsExpr = e3) ->
        analyzeExpression context e1
        analyzeExpression context e2
        analyzeExpression context e3
    | SynExpr.InterpolatedString(contents = contents) ->
        contents
        |> List.iter (function
            | SynInterpolatedStringPart.FillExpr(e, _) -> analyzeExpression context e
            | _ -> ())
    | SynExpr.DebugPoint(innerExpr = e) -> analyzeExpression context e
    | _ -> ()

and private visitMatchClause (context: CandidateDiscoveryContext) (SynMatchClause(whenExpr = whenOpt; resultExpr = e)) =
    whenOpt |> Option.iter (analyzeExpression context)
    analyzeExpression context e

and private visitBinding (context: CandidateDiscoveryContext) (SynBinding(expr = e)) =
    analyzeExpression context e

and private visitMemberDefn (context: CandidateDiscoveryContext) (defn: SynMemberDefn) =
    match defn with
    | SynMemberDefn.Member(memberDefn = b) -> visitBinding context b
    | SynMemberDefn.LetBindings(bindings = bs; trivia = _) -> bs |> List.iter (visitBinding context)
    | SynMemberDefn.AutoProperty(synExpr = e) -> analyzeExpression context e
    | SynMemberDefn.Interface(members = Some ms) -> ms |> List.iter (visitMemberDefn context)
    | SynMemberDefn.NestedType(typeDefn = typeDefn) -> visitTypeDefn context typeDefn
    | _ -> ()

and private visitTypeDefn (context: CandidateDiscoveryContext) (SynTypeDefn(typeRepr = repr; members = members)) =
    members |> List.iter (visitMemberDefn context)
    match repr with
    | SynTypeDefnRepr.ObjectModel(members = ms) -> ms |> List.iter (visitMemberDefn context)
    | _ -> ()

and private visitDecl (context: CandidateDiscoveryContext) (decl: SynModuleDecl) =
    match decl with
    | SynModuleDecl.Let(bindings = bs; trivia = _) -> bs |> List.iter (visitBinding context)
    | SynModuleDecl.Expr(expr = e) -> analyzeExpression context e
    | SynModuleDecl.NestedModule(decls = decls) -> decls |> List.iter (visitDecl context)
    | SynModuleDecl.Types(typeDefns = typeDefns) -> typeDefns |> List.iter (visitTypeDefn context)
    | _ -> ()

and private visitModule (context: CandidateDiscoveryContext) (SynModuleOrNamespace(decls = decls)) =
    decls |> List.iter (visitDecl context)

let private visitParsedInput (context: CandidateDiscoveryContext) (parsedInput: ParsedInput) =
    match parsedInput with
    | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) -> modules |> List.iter (visitModule context)
    | ParsedInput.SigFile _ -> ()

let findMutationCandidatesWithSource (discoveredUnionCases: DiscoveredUnionCase list) (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (source: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let context =
        { DiscoveredUnionCases = discoveredUnionCases
          AllowedCustomMutations = allowedCustomMutations
          AllowedBuiltInCategories = allowedBuiltInCategories
          File = file
          UnionCaseDeclarationRanges = UnionDiscovery.unionCaseDeclarationRangesInParsedInput parsedInput
          NextId = 1
          Candidates = []
          ProcessedFunctionRanges = Set.empty }

    visitParsedInput context parsedInput
    List.rev context.Candidates

let findMutationCandidates (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let source =
        if System.IO.File.Exists(file) then System.IO.File.ReadAllText(file)
        else ""

    let discoveredUnionCases = UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput
    findMutationCandidatesWithSource discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput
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

let findMutationCandidatesWithSource (discoveredUnionCases: DiscoveredUnionCase list) (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (source: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let mutable nextId : MutationId = 1
    let mutable acc : MutationCandidate list = []
    let unionCaseDeclarationRanges = UnionDiscovery.unionCaseDeclarationRangesInParsedInput parsedInput
    
    /// Prevent double-discovery of function identifiers already processed as application functions.
    let mutable processedFunctionRanges : Set<SourceRangeKey> = Set.empty

    let positionIsBefore (line, column) (otherLine, otherColumn) =
        line < otherLine || (line = otherLine && column < otherColumn)

    let rangesOverlap (first: range) (second: range) =
        positionIsBefore (first.StartLine, first.StartColumn) (second.EndLine, second.EndColumn)
        && positionIsBefore (second.StartLine, second.StartColumn) (first.EndLine, first.EndColumn)

    let addCandidate (kind: MutationKind) (r: range) =
        let isUnionCaseDeclaration =
            match kind with
            | MutationKind.Custom _ -> unionCaseDeclarationRanges |> List.exists (rangesOverlap r)
            | _ -> false

        if not isUnionCaseDeclaration then
            let candidate = { Id = nextId; Kind = kind; File = file; Range = r; Original = ""; Replacement = ""; SurvivorInterpretation = "" }
            nextId <- nextId + 1
            acc <- candidate :: acc

    let addBuiltInCandidate kind range =
        let mutationKind = BuiltIn kind
        if allowedBuiltInCategories |> List.contains (getCategory mutationKind) then
            addCandidate mutationKind range

    let tryAddCustomCandidate name (definition: MutationDefinition) (expr: SynExpr) =

        if isSameTypeUnionAndPayloadCase discoveredUnionCases definition then
            let hasMatchingDuPayloadTypes =
                hasMatchingPayloadTypes discoveredUnionCases definition.Original definition.Replacement

            let result =
                addCandidateForExpression name definition hasMatchingDuPayloadTypes processedFunctionRanges expr

            processedFunctionRanges <- result.ProcessedFunctionRanges
            result.CandidateRange
            |> Option.iter (addCandidate (MutationKind.Custom name))

    let checkIdent (names: string list) (r: range) =
        match names with
        | [ "op_Equality" ] | _ :: [ "op_Equality" ] | [ "=" ] -> addBuiltInCandidate EqualityToInequality r
        | [ "op_Inequality" ] | _ :: [ "op_Inequality" ] | [ "<>" ] -> addBuiltInCandidate InequalityToEquality r
        | [ "op_GreaterThan" ] | _ :: [ "op_GreaterThan" ] | [ ">" ] -> 
            addBuiltInCandidate GreaterToGreaterOrEqual r
            addBuiltInCandidate GreaterToLess r
            addBuiltInCandidate GreaterToLessOrEqual r
        | [ "op_GreaterThanOrEqual" ] | _ :: [ "op_GreaterThanOrEqual" ] | [ ">=" ] -> addBuiltInCandidate GreaterOrEqualToGreater r
        | [ "op_LessThan" ] | _ :: [ "op_LessThan" ] | [ "<" ] -> 
            addBuiltInCandidate LessToLessOrEqual r
            addBuiltInCandidate LessToGreater r
            addBuiltInCandidate LessToGreaterOrEqual r
        | [ "op_LessThanOrEqual" ] | _ :: [ "op_LessThanOrEqual" ] | [ "<=" ] -> addBuiltInCandidate LessOrEqualToLess r
        | [ "op_Addition" ] | _ :: [ "op_Addition" ] | [ "+" ] -> addBuiltInCandidate PlusToMinus r
        | [ "op_Subtraction" ] | _ :: [ "op_Subtraction" ] | [ "-" ] -> addBuiltInCandidate MinusToPlus r
        | [ "op_Multiply" ] | _ :: [ "op_Multiply" ] | [ "*" ] -> addBuiltInCandidate TimesToDivide r
        | [ "op_Divide" ] | _ :: [ "op_Divide" ] | [ "op_Division" ] | _ :: [ "op_Division" ] | [ "/" ] -> addBuiltInCandidate DivideToTimes r
        | [ "op_BooleanAnd" ] | _ :: [ "op_BooleanAnd" ] | [ "&&" ] -> addBuiltInCandidate AndToOr r
        | [ "op_BooleanOr" ] | _ :: [ "op_BooleanOr" ] | [ "||" ] -> addBuiltInCandidate OrToAnd r
        | [ "true" ] -> addBuiltInCandidate TrueToFalse r
        | [ "false" ] -> addBuiltInCandidate FalseToTrue r
        | _ -> ()

    
    let isSomeIdent (expr: SynExpr) : bool =
        match expr with
        | SynExpr.Ident(ident) -> ident.idText = "Some"
        | SynExpr.LongIdent(longDotId = synLongIdent) ->
            let names = synLongIdent.LongIdent |> List.map _.idText
            match names with
            | [ "Some" ] -> true
            | _ :: [ "Some" ] -> true
            | _ -> false
        | _ -> false

    let isNotIdent (expr: SynExpr) : bool =
        match expr with
        | SynExpr.Ident(ident) -> ident.idText = "not"
        | SynExpr.LongIdent(longDotId = synLongIdent) ->
            let names = synLongIdent.LongIdent |> List.map _.idText
            match names with
            | [ "not" ] -> true
            | _ :: [ "not" ] -> true
            | _ -> false
        | _ -> false

    let findCandidatesInExpression (expr: SynExpr) =
        match expr with
        | SynExpr.App(funcExpr = f; range = r) ->
            if isSomeIdent f then addBuiltInCandidate SomeToNone r

            allowedCustomMutations
            |> Map.iter (fun name definition -> tryAddCustomCandidate name definition expr)
            
        | SynExpr.LongIdent(longDotId = synLongIdent; range = m) ->
            let names = synLongIdent.LongIdent |> List.map _.idText
            checkIdent names m
            allowedCustomMutations
            |> Map.iter (fun name definition -> tryAddCustomCandidate name definition expr)
            
        | SynExpr.Ident(ident) ->
            checkIdent [ ident.idText ] ident.idRange
            allowedCustomMutations
            |> Map.iter (fun name definition -> tryAddCustomCandidate name definition expr)
            
        | SynExpr.Const(constant = SynConst.Bool(true); range = r) -> addBuiltInCandidate TrueToFalse r
        | SynExpr.Const(constant = SynConst.Bool(false); range = r) -> addBuiltInCandidate FalseToTrue r
        | SynExpr.ArrayOrListComputed(isArray = false; range = r) -> addBuiltInCandidate ReturnListValueToEmpty r
        | _ -> ()

    let rec analyzeExpression (expr: SynExpr) =
        findCandidatesInExpression expr
        visitChildren expr

    and visitChildren expr =                
        match expr with
        | SynExpr.AnonRecd(copyInfo = copyInfo; recordFields = fields) ->
                                                                copyInfo |> Option.iter (fun (e, _) -> analyzeExpression e)
                                                                fields |> List.iter (fun (_, _, e) -> analyzeExpression e)

                    
        | SynExpr.Paren(expr = e) -> analyzeExpression e
        | SynExpr.Quote(quotedExpr = e) -> analyzeExpression e
        | SynExpr.Typed(expr = e) -> analyzeExpression e
        | SynExpr.Tuple(exprs = exprs) -> exprs |> List.iter analyzeExpression
        | SynExpr.ArrayOrList(exprs = exprs) -> exprs |> List.iter analyzeExpression
        | SynExpr.Record(copyInfo = copyInfo; recordFields = fields) ->
                                                                copyInfo |> Option.iter (fun (e, _) -> analyzeExpression e)
                                                                fields |> List.iter (fun synRecordField ->
                                                                    match synRecordField with
                                                                    | SynExprRecordField(expr = Some e) -> analyzeExpression e
                                                                    | _ -> ())
        | SynExpr.New(expr = e) -> analyzeExpression e
        | SynExpr.While(whileExpr = e1; doExpr = e2) ->
                                                        analyzeExpression e1
                                                        analyzeExpression e2
        | SynExpr.WhileBang(whileExpr = e1; doExpr = e2) ->
                                                            analyzeExpression e1
                                                            analyzeExpression e2
        | SynExpr.For(identBody = e1; toBody = e2; doBody = e3) ->
                                                                    analyzeExpression e1
                                                                    analyzeExpression e2
                                                                    analyzeExpression e3
        | SynExpr.ForEach(enumExpr = e1; bodyExpr = e2) ->
                                                            analyzeExpression e1
                                                            analyzeExpression e2
        | SynExpr.ArrayOrListComputed(expr = e) -> analyzeExpression e
        | SynExpr.ComputationExpr(expr = e) -> analyzeExpression e
        | SynExpr.Lambda(body = e) -> analyzeExpression e
        | SynExpr.MatchLambda(matchClauses = clauses) -> clauses |> List.iter visitMatchClause
        | SynExpr.Match(expr = e; clauses = clauses) ->
                                                        analyzeExpression e
                                                        clauses |> List.iter visitMatchClause
        | SynExpr.MatchBang(expr = e; clauses = clauses) ->
                                                        analyzeExpression e
                                                        clauses |> List.iter visitMatchClause
        | SynExpr.Do(expr = e) -> analyzeExpression e
        | SynExpr.DoBang(expr = e) -> analyzeExpression e
        | SynExpr.LetOrUse(synLetOrUse) ->
                                            synLetOrUse.Bindings |> List.iter visitBinding
                                            analyzeExpression synLetOrUse.Body
        | SynExpr.TryWith(tryExpr = e1; withCases = clauses) ->
                                            analyzeExpression e1
                                            clauses |> List.iter visitMatchClause
        | SynExpr.TryFinally(tryExpr = e1; finallyExpr = e2) ->
                                        analyzeExpression e1
                                        analyzeExpression e2
        | SynExpr.Lazy(expr = e) -> analyzeExpression e
        | SynExpr.Sequential(expr1 = e1; expr2 = e2) ->
                                                    analyzeExpression e1
                                                    analyzeExpression e2
        | SynExpr.IfThenElse(ifExpr = e1; thenExpr = e2; elseExpr = e3Opt) ->
                                                    // Check if condition is negated with "not"
                                                    match e1 with
                                                    | SynExpr.App(funcExpr = f; argExpr = arg; range = r) when isNotIdent f ->
                                                        // Condition is "not (something)" - can remove the "not"
                                                        addBuiltInCandidate NotConditionToCondition r
                                                        analyzeExpression f
                                                        analyzeExpression arg
                                                    | _ ->
                                                        // Condition is not negated - can add "not"
                                                        addBuiltInCandidate ConditionToNotCondition e1.Range
                                                        analyzeExpression e1
                                                    analyzeExpression e2
                                                    e3Opt |> Option.iter analyzeExpression
        | SynExpr.LongIdentSet(expr = e) -> analyzeExpression e
        | SynExpr.DotGet(expr = e) -> analyzeExpression e
        | SynExpr.DotSet(targetExpr = e1; rhsExpr = e2) ->
                                                    analyzeExpression e1
                                                    analyzeExpression e2
        | SynExpr.Set(targetExpr = e1; rhsExpr = e2) ->
                                                    analyzeExpression e1
                                                    analyzeExpression e2
        | SynExpr.DotIndexedGet(objectExpr = e; indexArgs = idx) ->
                                                    analyzeExpression e
                                                    analyzeExpression idx
        | SynExpr.DotIndexedSet(objectExpr = e1; indexArgs = idx; valueExpr = e2) ->
                                                    analyzeExpression e1
                                                    analyzeExpression idx
                                                    analyzeExpression e2
        | SynExpr.IndexRange(expr1 = e1; expr2 = e2) ->
                                                    e1 |> Option.iter analyzeExpression
                                                    e2 |> Option.iter analyzeExpression
        | SynExpr.IndexFromEnd(expr = e) -> analyzeExpression e
        | SynExpr.DotNamedIndexedPropertySet(targetExpr = e1; argExpr = e2; rhsExpr = e3) ->
                                                    analyzeExpression e1
                                                    analyzeExpression e2
                                                    analyzeExpression e3
        | SynExpr.TypeTest(expr = e) -> analyzeExpression e
        | SynExpr.Upcast(expr = e) -> analyzeExpression e
        | SynExpr.Downcast(expr = e) -> analyzeExpression e
        | SynExpr.InferredUpcast(expr = e) -> analyzeExpression e
        | SynExpr.InferredDowncast(expr = e) -> analyzeExpression e
        | SynExpr.AddressOf(expr = e) -> analyzeExpression e
        | SynExpr.TraitCall(argExpr = e) -> analyzeExpression e
        | SynExpr.JoinIn(lhsExpr = e1; rhsExpr = e2) ->
                                                    analyzeExpression e1
                                                    analyzeExpression e2
        | SynExpr.YieldOrReturn(expr = e) -> analyzeExpression e
        | SynExpr.App(funcExpr = e1; argExpr = e2) ->
                                                analyzeExpression e1
                                                analyzeExpression e2
        | SynExpr.Fixed(expr = e) -> analyzeExpression e
        | SynExpr.InterpolatedString(contents = contents) ->
                                                contents |> List.iter (function
                                                    | SynInterpolatedStringPart.FillExpr(e, _) -> analyzeExpression e
                                                    | _ -> ())
        | SynExpr.DebugPoint(innerExpr = e) -> analyzeExpression e
        | SynExpr.Dynamic(funcExpr = e1; argExpr = e2) ->
                                                analyzeExpression e1
                                                analyzeExpression e2
        | SynExpr.Const(constant = c; range = r) -> ()
        | _ -> ()

    and visitMatchClause (SynMatchClause(whenExpr = whenOpt; resultExpr = e)) =
                                                whenOpt |> Option.iter analyzeExpression
                                                analyzeExpression e

    and visitBinding (SynBinding(expr = e)) = analyzeExpression e

    and visitMemberDefn (defn: SynMemberDefn) =
        match defn with
        | SynMemberDefn.Member(memberDefn = b) -> visitBinding b
        | SynMemberDefn.LetBindings(bindings = bs; trivia = _) -> bs |> List.iter visitBinding
        | SynMemberDefn.AutoProperty(synExpr = e) -> analyzeExpression e
        | SynMemberDefn.Interface(members = Some ms) -> ms |> List.iter visitMemberDefn
        | SynMemberDefn.NestedType(typeDefn = typeDefn) -> visitTypeDefn typeDefn
        | _ -> ()

    and visitTypeDefn (SynTypeDefn(typeRepr = repr; members = members)) =
        members |> List.iter visitMemberDefn
        match repr with
        | SynTypeDefnRepr.ObjectModel(members = ms) -> ms |> List.iter visitMemberDefn
        | _ -> ()

    and visitDecl (decl: SynModuleDecl) =
        match decl with
        | SynModuleDecl.Let(bindings = bs; trivia = _) -> bs |> List.iter visitBinding
        | SynModuleDecl.Expr(expr = e) -> analyzeExpression e
        | SynModuleDecl.NestedModule(decls = decls) -> decls |> List.iter visitDecl
        | SynModuleDecl.Types(typeDefns = typeDefns) -> typeDefns |> List.iter visitTypeDefn
        | _ -> ()
        
    let visitModule (SynModuleOrNamespace(decls = decls)) =
        decls |> List.iter visitDecl

    match parsedInput with
    | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) -> modules |> List.iter visitModule
    | ParsedInput.SigFile _ -> ()

    List.rev acc

let findMutationCandidates (allowedCustomMutations: Map<string, MutationDefinition>) (allowedBuiltInCategories: MutationCategory list) (file: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let source =
        if System.IO.File.Exists(file) then System.IO.File.ReadAllText(file)
        else ""

    let discoveredUnionCases = UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput
    findMutationCandidatesWithSource discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput
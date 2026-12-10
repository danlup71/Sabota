module Sabota.Visitor

open System.Linq
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text

open Sabota.MutationCandidates
open Sabota.MutationTypes

// TODO danlup after prototyping refactor out with a proper algorithm. On top of that is getting worst after unionDiscovery
// for DU custom mutation support is missing the real AST checked-symbol filtering so at the end of this we need a proper refactor no question

let findMutationCandidatesWithSource (customDefinitions: Map<string, MutationDefinition>) mutationCategories (file: string) (source: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let mutable nextId : MutationId = 1
    let mutable acc : MutationCandidate list = []
    let enabledCategories : MutationCategory list = mutationCategories
    let discoveredUnionCases = UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput
    let unionCaseDeclarationRanges = UnionDiscovery.unionCaseDeclarationRangesInParsedInput parsedInput
    
    /// Prevent double-discovery of function identifiers already processed as application functions.
    let mutable processedFunctionRanges : Set<int * int * int * int> = Set.empty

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

    let isEnabled (kind: MutationKind) =
        getCategory kind
        |> enabledCategories.Contains
        
    let tryAddMutationCandidate kind range =
        let mutationKind = BuiltIn kind
        if isEnabled mutationKind then
            addCandidate mutationKind range

    let rangeKey (r: range) = r.StartLine, r.StartColumn, r.EndLine, r.EndColumn

    let rec tryGetIdentifier (expr: SynExpr) =
        match expr with
        | SynExpr.Ident ident -> Some ([ ident.idText ], ident.idRange)
        | SynExpr.LongIdent(longDotId = synLongIdent; range = r) ->
            Some (synLongIdent.LongIdent |> List.map _.idText, r)
        | SynExpr.Paren(expr = innerExpr) -> tryGetIdentifier innerExpr
        | _ -> None

    let identifierMatches (configuredName: string) (names: string list) =
        let configuredNames = configuredName.Split('.', System.StringSplitOptions.RemoveEmptyEntries) |> Array.toList
        configuredNames = names

    let hasMatchingPayloadTypes (originalName: string) (replacementName: string) =
        let matchesCase configuredName (unionCase: DiscoveredUnionCase) =
            configuredName = unionCase.Name || configuredName = unionCase.Original

        discoveredUnionCases
        |> List.exists (fun originalCase ->
            matchesCase originalName originalCase
            && Option.isSome originalCase.PayloadTypes
            && discoveredUnionCases
               |> List.exists (fun replacementCase ->
                   matchesCase replacementName replacementCase
                   && originalCase.UnionTypeName = replacementCase.UnionTypeName
                   && originalCase.PayloadTypes = replacementCase.PayloadTypes))

    let hasGeneratedUnionMutationName name (definition: MutationDefinition) =
        let caseName (configuredName: string) =
            configuredName.Split('.', System.StringSplitOptions.RemoveEmptyEntries)
            |> Array.tryLast
            |> Option.defaultValue configuredName

        let expectedName = $"{caseName definition.Original}To{caseName definition.Replacement}"
        if name = expectedName then
            true
        elif name.StartsWith($"{expectedName}_", System.StringComparison.Ordinal) then
            let suffix = name.Substring(expectedName.Length + 1)
            suffix.Length > 0 && suffix |> Seq.forall System.Char.IsDigit
        else
            false

    let hasCompatibleGeneratedUnionCases name (definition: MutationDefinition) =
        if not (hasGeneratedUnionMutationName name definition) then
            true
        else
            let matchingCases configuredName =
                discoveredUnionCases
                |> List.filter (fun unionCase ->
                    configuredName = unionCase.Name || configuredName = unionCase.Original)

            let originalCases = matchingCases definition.Original
            let replacementCases = matchingCases definition.Replacement

            if List.isEmpty originalCases && List.isEmpty replacementCases then
                true
            elif List.isEmpty originalCases || List.isEmpty replacementCases then
                false
            else
                originalCases
                |> List.exists (fun originalCase ->
                    replacementCases
                    |> List.exists (fun replacementCase ->
                        originalCase.UnionTypeName = replacementCase.UnionTypeName
                        && originalCase.PayloadTypes = replacementCase.PayloadTypes))

    let tryAddCustomCandidate name (definition: MutationDefinition) (expr: SynExpr) =
        if not (System.String.IsNullOrWhiteSpace definition.Original)
           && hasCompatibleGeneratedUnionCases name definition then
            match expr with
            | SynExpr.App(funcExpr = funcExpr; range = r) ->
                match tryGetIdentifier funcExpr with
                | Some (names, functionRange) when identifierMatches definition.Original names ->
                    let candidateRange =
                        if hasMatchingPayloadTypes definition.Original definition.Replacement
                           || hasGeneratedUnionMutationName name definition then
                            functionRange
                        else r
                    addCandidate (MutationKind.Custom name) candidateRange
                    processedFunctionRanges <- processedFunctionRanges.Add(rangeKey functionRange)
                | _ -> ()
            | SynExpr.Ident ident ->
                let r = ident.idRange
                if not (processedFunctionRanges.Contains(rangeKey r))
                   && identifierMatches definition.Original [ ident.idText ] then
                    addCandidate (MutationKind.Custom name) r
            | SynExpr.LongIdent(longDotId = synLongIdent; range = r) ->
                let names = synLongIdent.LongIdent |> List.map _.idText
                if not (processedFunctionRanges.Contains(rangeKey r))
                   && identifierMatches definition.Original names then
                    addCandidate (MutationKind.Custom name) r
            | _ -> ()

    let checkIdent (names: string list) (r: range) =
        match names with
        | [ "op_Equality" ] | _ :: [ "op_Equality" ] | [ "=" ] -> tryAddMutationCandidate EqualityToInequality r
        | [ "op_Inequality" ] | _ :: [ "op_Inequality" ] | [ "<>" ] -> tryAddMutationCandidate InequalityToEquality r
        | [ "op_GreaterThan" ] | _ :: [ "op_GreaterThan" ] | [ ">" ] -> 
            tryAddMutationCandidate GreaterToGreaterOrEqual r
            tryAddMutationCandidate GreaterToLess r
            tryAddMutationCandidate GreaterToLessOrEqual r
        | [ "op_GreaterThanOrEqual" ] | _ :: [ "op_GreaterThanOrEqual" ] | [ ">=" ] -> tryAddMutationCandidate GreaterOrEqualToGreater r
        | [ "op_LessThan" ] | _ :: [ "op_LessThan" ] | [ "<" ] -> 
            tryAddMutationCandidate LessToLessOrEqual r
            tryAddMutationCandidate LessToGreater r
            tryAddMutationCandidate LessToGreaterOrEqual r
        | [ "op_LessThanOrEqual" ] | _ :: [ "op_LessThanOrEqual" ] | [ "<=" ] -> tryAddMutationCandidate LessOrEqualToLess r
        | [ "op_Addition" ] | _ :: [ "op_Addition" ] | [ "+" ] -> tryAddMutationCandidate PlusToMinus r
        | [ "op_Subtraction" ] | _ :: [ "op_Subtraction" ] | [ "-" ] -> tryAddMutationCandidate MinusToPlus r
        | [ "op_Multiply" ] | _ :: [ "op_Multiply" ] | [ "*" ] -> tryAddMutationCandidate TimesToDivide r
        | [ "op_Divide" ] | _ :: [ "op_Divide" ] | [ "op_Division" ] | _ :: [ "op_Division" ] | [ "/" ] -> tryAddMutationCandidate DivideToTimes r
        | [ "op_BooleanAnd" ] | _ :: [ "op_BooleanAnd" ] | [ "&&" ] -> tryAddMutationCandidate AndToOr r
        | [ "op_BooleanOr" ] | _ :: [ "op_BooleanOr" ] | [ "||" ] -> tryAddMutationCandidate OrToAnd r
        | [ "true" ] -> tryAddMutationCandidate TrueToFalse r
        | [ "false" ] -> tryAddMutationCandidate FalseToTrue r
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

    let discoverMutations (expr: SynExpr) =
        match expr with
        | SynExpr.App(funcExpr = f; range = r) ->
            if isSomeIdent f && isEnabled (BuiltIn SomeToNone) then
                tryAddMutationCandidate SomeToNone r

            customDefinitions
            |> Map.iter (fun name definition -> tryAddCustomCandidate name definition expr)
        | SynExpr.LongIdent(longDotId = synLongIdent; range = m) ->
            let names = synLongIdent.LongIdent |> List.map _.idText
            checkIdent names m
            customDefinitions
            |> Map.iter (fun name definition -> tryAddCustomCandidate name definition expr)
        | SynExpr.Ident(ident) ->
            checkIdent [ ident.idText ] ident.idRange
            customDefinitions
            |> Map.iter (fun name definition -> tryAddCustomCandidate name definition expr)
        | SynExpr.Const(constant = SynConst.Bool(true); range = r) -> tryAddMutationCandidate TrueToFalse r
        | SynExpr.Const(constant = SynConst.Bool(false); range = r) -> tryAddMutationCandidate FalseToTrue r
        | SynExpr.ArrayOrListComputed(isArray = false; range = r) -> tryAddMutationCandidate ReturnListValueToEmpty r
        | _ -> ()

    let rec analyzeExpr (expr: SynExpr) =
        discoverMutations expr
        visitChildren expr

    and visitChildren expr =                
        match expr with
        | SynExpr.AnonRecd(copyInfo = copyInfo; recordFields = fields) ->
                                                                copyInfo |> Option.iter (fun (e, _) -> analyzeExpr e)
                                                                fields |> List.iter (fun (_, _, e) -> analyzeExpr e)

                    
        | SynExpr.Paren(expr = e) -> analyzeExpr e
        | SynExpr.Quote(quotedExpr = e) -> analyzeExpr e
        | SynExpr.Typed(expr = e) -> analyzeExpr e
        | SynExpr.Tuple(exprs = exprs) -> exprs |> List.iter analyzeExpr
        | SynExpr.ArrayOrList(exprs = exprs) -> exprs |> List.iter analyzeExpr
        | SynExpr.Record(copyInfo = copyInfo; recordFields = fields) ->
                                                                copyInfo |> Option.iter (fun (e, _) -> analyzeExpr e)
                                                                fields |> List.iter (fun synRecordField ->
                                                                    match synRecordField with
                                                                    | SynExprRecordField(expr = Some e) -> analyzeExpr e
                                                                    | _ -> ())
        | SynExpr.New(expr = e) -> analyzeExpr e
        | SynExpr.While(whileExpr = e1; doExpr = e2) ->
                                                        analyzeExpr e1
                                                        analyzeExpr e2
        | SynExpr.WhileBang(whileExpr = e1; doExpr = e2) ->
                                                            analyzeExpr e1
                                                            analyzeExpr e2
        | SynExpr.For(identBody = e1; toBody = e2; doBody = e3) ->
                                                                    analyzeExpr e1
                                                                    analyzeExpr e2
                                                                    analyzeExpr e3
        | SynExpr.ForEach(enumExpr = e1; bodyExpr = e2) ->
                                                            analyzeExpr e1
                                                            analyzeExpr e2
        | SynExpr.ArrayOrListComputed(expr = e) -> analyzeExpr e
        | SynExpr.ComputationExpr(expr = e) -> analyzeExpr e
        | SynExpr.Lambda(body = e) -> analyzeExpr e
        | SynExpr.MatchLambda(matchClauses = clauses) -> clauses |> List.iter visitMatchClause
        | SynExpr.Match(expr = e; clauses = clauses) ->
                                                        analyzeExpr e
                                                        clauses |> List.iter visitMatchClause
        | SynExpr.MatchBang(expr = e; clauses = clauses) ->
                                                        analyzeExpr e
                                                        clauses |> List.iter visitMatchClause
        | SynExpr.Do(expr = e) -> analyzeExpr e
        | SynExpr.DoBang(expr = e) -> analyzeExpr e
        | SynExpr.LetOrUse(synLetOrUse) ->
                                            synLetOrUse.Bindings |> List.iter visitBinding
                                            analyzeExpr synLetOrUse.Body
        | SynExpr.TryWith(tryExpr = e1; withCases = clauses) ->
                                            analyzeExpr e1
                                            clauses |> List.iter visitMatchClause
        | SynExpr.TryFinally(tryExpr = e1; finallyExpr = e2) ->
                                        analyzeExpr e1
                                        analyzeExpr e2
        | SynExpr.Lazy(expr = e) -> analyzeExpr e
        | SynExpr.Sequential(expr1 = e1; expr2 = e2) ->
                                                    analyzeExpr e1
                                                    analyzeExpr e2
        | SynExpr.IfThenElse(ifExpr = e1; thenExpr = e2; elseExpr = e3Opt) ->
                                                    // Check if condition is negated with "not"
                                                    match e1 with
                                                    | SynExpr.App(funcExpr = f; argExpr = arg; range = r) when isNotIdent f && isEnabled (BuiltIn ConditionToNotCondition) ->
                                                        // Condition is "not (something)" - can remove the "not"
                                                        tryAddMutationCandidate NotConditionToCondition r
                                                        analyzeExpr f
                                                        analyzeExpr arg
                                                    | _ ->
                                                        // Condition is not negated - can add "not"
                                                        if isEnabled (BuiltIn ConditionToNotCondition) then
                                                            tryAddMutationCandidate ConditionToNotCondition e1.Range
                                                        analyzeExpr e1
                                                    analyzeExpr e2
                                                    e3Opt |> Option.iter analyzeExpr
        | SynExpr.LongIdentSet(expr = e) -> analyzeExpr e
        | SynExpr.DotGet(expr = e) -> analyzeExpr e
        | SynExpr.DotSet(targetExpr = e1; rhsExpr = e2) ->
                                                    analyzeExpr e1
                                                    analyzeExpr e2
        | SynExpr.Set(targetExpr = e1; rhsExpr = e2) ->
                                                    analyzeExpr e1
                                                    analyzeExpr e2
        | SynExpr.DotIndexedGet(objectExpr = e; indexArgs = idx) ->
                                                    analyzeExpr e
                                                    analyzeExpr idx
        | SynExpr.DotIndexedSet(objectExpr = e1; indexArgs = idx; valueExpr = e2) ->
                                                    analyzeExpr e1
                                                    analyzeExpr idx
                                                    analyzeExpr e2
        | SynExpr.IndexRange(expr1 = e1; expr2 = e2) ->
                                                    e1 |> Option.iter analyzeExpr
                                                    e2 |> Option.iter analyzeExpr
        | SynExpr.IndexFromEnd(expr = e) -> analyzeExpr e
        | SynExpr.DotNamedIndexedPropertySet(targetExpr = e1; argExpr = e2; rhsExpr = e3) ->
                                                    analyzeExpr e1
                                                    analyzeExpr e2
                                                    analyzeExpr e3
        | SynExpr.TypeTest(expr = e) -> analyzeExpr e
        | SynExpr.Upcast(expr = e) -> analyzeExpr e
        | SynExpr.Downcast(expr = e) -> analyzeExpr e
        | SynExpr.InferredUpcast(expr = e) -> analyzeExpr e
        | SynExpr.InferredDowncast(expr = e) -> analyzeExpr e
        | SynExpr.AddressOf(expr = e) -> analyzeExpr e
        | SynExpr.TraitCall(argExpr = e) -> analyzeExpr e
        | SynExpr.JoinIn(lhsExpr = e1; rhsExpr = e2) ->
                                                    analyzeExpr e1
                                                    analyzeExpr e2
        | SynExpr.YieldOrReturn(expr = e) -> analyzeExpr e
        | SynExpr.App(funcExpr = e1; argExpr = e2) ->
                                                analyzeExpr e1
                                                analyzeExpr e2
        | SynExpr.Fixed(expr = e) -> analyzeExpr e
        | SynExpr.InterpolatedString(contents = contents) ->
                                                contents |> List.iter (function
                                                    | SynInterpolatedStringPart.FillExpr(e, _) -> analyzeExpr e
                                                    | _ -> ())
        | SynExpr.DebugPoint(innerExpr = e) -> analyzeExpr e
        | SynExpr.Dynamic(funcExpr = e1; argExpr = e2) ->
                                                analyzeExpr e1
                                                analyzeExpr e2
        | SynExpr.Const(constant = c; range = r) -> ()
        | _ -> ()

    and visitMatchClause (SynMatchClause(whenExpr = whenOpt; resultExpr = e)) =
                                                whenOpt |> Option.iter analyzeExpr
                                                analyzeExpr e

    and visitBinding (SynBinding(expr = e)) = analyzeExpr e

    and visitMemberDefn (defn: SynMemberDefn) =
        match defn with
        | SynMemberDefn.Member(memberDefn = b) -> visitBinding b
        | SynMemberDefn.LetBindings(bindings = bs; trivia = _) -> bs |> List.iter visitBinding
        | SynMemberDefn.AutoProperty(synExpr = e) -> analyzeExpr e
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
        | SynModuleDecl.Expr(expr = e) -> analyzeExpr e
        | SynModuleDecl.NestedModule(decls = decls) -> decls |> List.iter visitDecl
        | SynModuleDecl.Types(typeDefns = typeDefns) -> typeDefns |> List.iter visitTypeDefn
        | _ -> ()
        
    let visitModule (SynModuleOrNamespace(decls = decls)) =
        decls |> List.iter visitDecl

    match parsedInput with
    | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) -> modules |> List.iter visitModule
    | ParsedInput.SigFile _ -> ()

    List.rev acc

let findMutationCandidates (customDefinitions: Map<string, MutationDefinition>) mutationCategories (file: string) (parsedInput: ParsedInput) : MutationCandidate list =
    let source =
        if System.IO.File.Exists(file) then System.IO.File.ReadAllText(file)
        else ""

    findMutationCandidatesWithSource customDefinitions mutationCategories file source parsedInput
module Mock

open System
open System.Diagnostics
open System.IO
open FSharp.Compiler.Text
open Sabota.MuationDefinitions
open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.WorkspaceTypes
open Sabota.Discovery
open Sabota.MutatorTypes
open Sabota.DiagnosticTypes
open Sabota.CompilerDiagnosticsTypes
open Sabota.Files
open Sabota.FilesTypes
open Sabota.Performance
open Sabota.Workspace
open Xunit
open TestApp

let SourceSlice (source: string) (sourceRange: range) =
    let lines = source.Split('\n')
    let offset line column =
        let precedingLinesLength =
            lines
            |> Array.take (line - 1)
            |> Array.sumBy (fun text -> text.Length + 1)
        precedingLinesLength + column

    let startOffset = offset sourceRange.StartLine sourceRange.StartColumn
    let endOffset = offset sourceRange.EndLine sourceRange.EndColumn
    source.Substring(startOffset, endOffset - startOffset)

let createBooleanCandidate (file: string) (source: string) (id: int) (mutation: BuiltInMutation) (original: string) (replacement: string) :
    Mutation =
    let startOffset = source.IndexOf(original, StringComparison.Ordinal)
    if startOffset < 0 then
        invalidArg (nameof source) $"Could not find '{original}' in the source."

    let prefix = source.Substring(0, startOffset)
    let startLine = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
    let startColumn = startOffset - prefix.LastIndexOf('\n') - 1
    let range = Range.mkRange file (Position.mkPos startLine startColumn) (Position.mkPos startLine (startColumn + original.Length))

    { Id = id
      Kind = BuiltIn mutation
      File = file
      Range = range
      MutationSiteRange = None
      CustomMatchClauseContext = None
      CustomUnionTypeName = None
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the boolean mutation." }

let createCustomCandidate (file: string) (source: string) (id: int) (name: string) (original: string) (replacement: string) :
    Mutation =
    let startOffset = source.IndexOf(original, StringComparison.Ordinal)
    if startOffset < 0 then
        invalidArg (nameof source) $"Could not find '{original}' in the source."

    let prefix = source.Substring(0, startOffset)
    let startLine = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
    let startColumn = startOffset - prefix.LastIndexOf('\n') - 1
    let range = Range.mkRange file (Position.mkPos startLine startColumn) (Position.mkPos startLine (startColumn + original.Length))

    { Id = id
      Kind = MutationKind.Custom name
      File = file
      Range = range
      MutationSiteRange = None
      CustomMatchClauseContext = None
      CustomUnionTypeName = Some "Product.Choice"
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the custom mutation." }

let fakeCandidate (file: string) (id: int) (range: range) (original: string) (replacement: string) : Mutation =
    { Id = id
      Kind = BuiltIn BuiltInMutation.ReturnListValueToEmpty
      File = file
      Range = range
      MutationSiteRange = Some range
      CustomMatchClauseContext = None
      CustomUnionTypeName = None
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the ReturnListValue mutation." }

let fakeEqualityCandidate (candidate: Mutation) (range: range) (original: string) (replacement: string) : Mutation =
    { candidate with
        Id = candidate.Id + 1
        Range = range
        MutationSiteRange = None
        Original = original
        Replacement = replacement }

let fakeCustomCandidate
    (file: string)
    (id: int)
    (range: range)
    (name: string)
    (customUnionTypeName: string)
    (original: string)
    (replacement: string)
    : Mutation =
    { Id = id
      Kind = MutationKind.Custom name
      File = file
      Range = range
      MutationSiteRange = Some range
      CustomMatchClauseContext = None
      CustomUnionTypeName = Some customUnionTypeName
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the custom mutation." }

let setCustomUnionTypeNameForCandidate (candidate: Mutation) =
    let unionTypeName = if candidate.Id = 3 then "Product.SecondChoice" else "Product.Choice"
    { candidate with CustomUnionTypeName = Some unionTypeName }

let setSharedDURecoveryUnionTypeForCandidate (candidate: Mutation) =
    let unionTypeName =
        match candidate.Id with
        | 1 -> "Product.SingleAlpha"
        | 2
        | 3 -> "Product.MultiChoice"
        | _ -> "Product.SingleDelta"
    { candidate with CustomUnionTypeName = Some unionTypeName }

let setCustomRecoverySeparateSitesSameDUUnionTypeNameForCandidate (candidate: Mutation) =
    { candidate with
        CustomUnionTypeName = Some (Stub.CustomRecoverySeparateSitesSameDUUnionTypeName candidate.Id) }

let clearCustomUnionTypeNameForActivationId
    (activationId: int)
    (batchFile: SourceFileWithMutationCandidates)
    =
    { batchFile with
        Candidates =
            batchFile.Candidates
            |> List.map (fun (indexed: MutationWithActivationId) ->
                if indexed.ActivationId = activationId then
                    { indexed with Candidate = { indexed.Candidate with CustomUnionTypeName = None } }
                else
                    indexed) }

let createCustomMatchSiteCandidate (file: string) (source: string) (id: int) (name: string) (original: string) (replacement: string) :
    Mutation =
    let candidate = createCustomCandidate file source id name original replacement
    let line = source.Split('\n')[candidate.Range.StartLine - 1]
    let resultStartColumn =
        let arrowOffset = line.IndexOf("->", candidate.Range.EndColumn, StringComparison.Ordinal)
        if arrowOffset < 0 then
            invalidArg (nameof source) "The custom match site has no clause arrow."

        let mutable column = arrowOffset + 2
        while column < line.Length && Char.IsWhiteSpace line[column] do
            column <- column + 1
        column
    let resultRange =
        Range.mkRange
            file
            (Position.mkPos candidate.Range.StartLine resultStartColumn)
            (Position.mkPos candidate.Range.StartLine (line.TrimEnd('\r').Length))

    { candidate with
        CustomMatchClauseContext =
            Some
                { PatternRange = candidate.Range
                  ResultRange = resultRange
                  CasePatternRange = candidate.Range
                  GuardRange = None
                  IsNullaryCase = true
                  PayloadPatternCount = 0 } }

let createMutationBatchFile (file: string) (source: string) (allowedBuiltInCategories: MutationCategory list) =
    let candidates =
        if List.contains MutationCategory.Arithmetic allowedBuiltInCategories then
            let ioMock = IoMock.Create()
            ioMock.InMemoryFileSystem.AddFile file source
            discoverMutationsForFileWithIO ioMock.InMemoryFileSystem.IO Map.empty file allowedBuiltInCategories
        else
            TestApp.parseSource source
            |> Sabota.Visitor.findMutationCandidates Map.empty allowedBuiltInCategories file
            |> List.map (enrich Map.empty)

    assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
    |> List.head

let findArithmeticMutationCandidates (source: string) =
    let batchFile = createMutationBatchFile Stub.TestFsName source [ MutationCategory.Arithmetic ]
    batchFile.Candidates |> List.map _.Candidate

let mockMutationResult (original: Mutation) (source: string) (status: MutationStatus) =
    Sabota.Report.createMutationResult original source
        { Status = status
          Interpretation = original.SurvivorInterpretation }

type FakeMutationSiteRange =
    { Id: int
      Kind: MutationKind
      StartOffset: int
      EndOffset: int }

let private createCandidateWithSiteRange
    (file: string)
    (source: string)
    (site: FakeMutationSiteRange)
    (survivorInterpretation: string)
    : Mutation =
    let range =
        Range.mkRange
            file
            (Position.mkPos 1 site.StartOffset)
            (Position.mkPos 1 site.EndOffset)
    let original = source.Substring(site.StartOffset, site.EndOffset - site.StartOffset)

    { Id = site.Id
      Kind = site.Kind
      File = file
      Range = range
      MutationSiteRange = Some range
      CustomMatchClauseContext = None
      CustomUnionTypeName = None
      Original = original
      Replacement = $"mutated-{site.Id}"
      SurvivorInterpretation = survivorInterpretation }

let fakeCandidateWithSiteRange (file: string) (source: string) (site: FakeMutationSiteRange) : Mutation =
    createCandidateWithSiteRange file source site "The tests did not detect the mutation."

let createBatchFileWithFakeMutationRanges (file: string) (source: string) (ranges: (int * int * int) list) =
    let candidates =
        ranges
        |> List.map (fun (id, startOffset, endOffset) ->
            createCandidateWithSiteRange
                file
                source
                { Id = id
                  Kind = BuiltIn BuiltInMutation.PlusToMinus
                  StartOffset = startOffset
                  EndOffset = endOffset }
                "The tests did not detect the arithmetic mutation.")

    assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
    |> List.head

type CustomRecoveryTestWorkspace =
    { BaseDirectory: string option
      IO: Sabota.Types.IO.IO
      SolutionRoot: string
      WorkFolder: string
      WorkSolutionDir: string
      TestProject: string
      SourceFile: string
      BatchFiles: SourceFileWithMutationCandidates list }

type CustomRecoveryBuildOutcome =
    | CustomRecoveryBuildSucceeds
    | CustomRecoveryBuildFailsAt of int list

type CustomRecoveryBuildCase =
    { ActiveRuntimeIndexes: int list
      Outcome: CustomRecoveryBuildOutcome }

let private createCustomRecoveryTestWorkspaceWithIO
    (io: Sabota.Types.IO.IO)
    (baseDir: string)
    (baseDirectory: string option)
    : CustomRecoveryTestWorkspace =
    let solutionRoot = io.Path.Combine baseDir "Product"
    let workFolder = io.Path.Combine baseDir "CustomWork"
    let workSolutionDir = io.Path.Combine workFolder "Product"
    io.Directory.Create solutionRoot
    io.Directory.Create workSolutionDir

    let projectFile = io.Path.Combine solutionRoot "Product.fsproj"
    let caseFile = io.Path.Combine solutionRoot "Choice.fs"
    let sourceFile = io.Path.Combine solutionRoot "Use.fs"
    let testProject = io.Path.Combine workFolder "ProductTests.fsproj"
    let source = String.concat Environment.NewLine [ "module Use"; ""; "open Product"; ""; "let first = Alpha"; "let second = Beta"; "let third = Gamma" ]

    io.File.WriteAllText projectFile (String.concat Environment.NewLine
        [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
          "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
          "  <ItemGroup><Compile Include=\"Choice.fs\" /><Compile Include=\"Use.fs\" /></ItemGroup>"
          "</Project>"])
    io.File.WriteAllText caseFile "module Product\ntype Choice = | Alpha | Beta | Gamma"
    io.File.WriteAllText sourceFile source
    copyDirectoryRecursiveWithIO io solutionRoot workSolutionDir

    let candidates =
        [ createCustomCandidate sourceFile source 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomCandidate sourceFile source 2 "BetaToMissing" "Beta" "MissingBeta"
          createCustomCandidate sourceFile source 3 "GammaToAlpha" "Gamma" "Alpha" ]

    { BaseDirectory = baseDirectory
      IO = io
      SolutionRoot = solutionRoot
      WorkFolder = workFolder
      WorkSolutionDir = workSolutionDir
      TestProject = testProject
      SourceFile = sourceFile
      BatchFiles = assignActivationIds [ { File = sourceFile; Source = source; Candidates = candidates } ] }

let createCustomRecoveryTestWorkspace () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    createCustomRecoveryTestWorkspaceWithIO Sabota.Types.IO.system baseDir (Some baseDir)

let createInMemoryCustomRecoveryTestWorkspace () =
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let baseDir = io.Path.Combine (io.Path.GetTempPath()) "CustomRecovery"
    createCustomRecoveryTestWorkspaceWithIO io baseDir None

let cleanCustomRecoveryTestWorkspace workspace =
    workspace.BaseDirectory |> Option.iter TestApp.CleanSimulatedEnvironment

let private customDiagnosticForRuntimeIndexAtFile
    (workspace: CustomRecoveryTestWorkspace)
    (workFile: string)
    runtimeIndex
    =
    let generatedSource = workspace.IO.File.ReadAllText workFile
    let marker = $"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\""
    let offset = generatedSource.IndexOf(marker, StringComparison.Ordinal)
    if offset < 0 then
        failwithf "Runtime index %d was not applied in %s." runtimeIndex workFile

    let prefix = generatedSource.Substring(0, offset)
    let line = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
    let column = offset - prefix.LastIndexOf('\n')
    let rawText = $"{workFile}({line},{column}): error FS0039: Missing replacement for runtime index {runtimeIndex}."
    parseCompilerDiagnostics rawText |> List.exactlyOne

let customDiagnosticForRuntimeIndex (workspace: CustomRecoveryTestWorkspace) runtimeIndex =
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    customDiagnosticForRuntimeIndexAtFile workspace workFile runtimeIndex

let createCustomRecoveryBuildBatch
    (workspace: CustomRecoveryTestWorkspace)
    (workFile: string)
    (attempts: ResizeArray<int list>)
    (runtimeIndexes: int list)
    (buildCases: CustomRecoveryBuildCase list)
    =
    let success: RunnerBatchResult =
        { Failure = None
          StandardOutput = ""
          StandardError = ""
          Diagnostics = [] }

    let failAt failedRuntimeIndexes =
        let diagnostics = failedRuntimeIndexes |> List.map (customDiagnosticForRuntimeIndexAtFile workspace workFile)
        { Failure = Some RunnerOutcome.OutcomeBuildFailed
          StandardOutput = diagnostics |> List.map _.RawText |> String.concat Environment.NewLine
          StandardError = ""
          Diagnostics = diagnostics }

    fun _testProject _workingDirectory _timeoutSeconds _collector ->
        let generatedSource = workspace.IO.File.ReadAllText workFile
        let activeRuntimeIndexes =
            runtimeIndexes
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        match buildCases |> List.tryFind (fun buildCase -> buildCase.ActiveRuntimeIndexes = activeRuntimeIndexes) with
        | Some { Outcome = CustomRecoveryBuildSucceeds } -> success
        | Some { Outcome = CustomRecoveryBuildFailsAt failedRuntimeIndexes } -> failAt failedRuntimeIndexes
        | None -> failwithf "Unexpected custom recovery build with active runtime indexes %A." activeRuntimeIndexes

let runScriptedSameSiteCustomRecovery (workspace: CustomRecoveryTestWorkspace) =
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "let choose value = match value with | Alpha -> 1" ]
    let candidates =
        [ createCustomMatchSiteCandidate workspace.SourceFile source 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomMatchSiteCandidate workspace.SourceFile source 2 "BetaToMissing" "Alpha" "MissingBeta"
          createCustomMatchSiteCandidate workspace.SourceFile source 3 "AlphaToGamma" "Alpha" "Gamma" ]
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1; 2; 3 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 1 ] }
              { ActiveRuntimeIndexes = [ 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 2 ] }
              { ActiveRuntimeIndexes = [ 3 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    let result =
        buildCustomMutationBatchUntilCompilesWithIO
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            batchFiles
            (instrumentCreateTimeCollector ())

    result, attempts, workFile, buildBatch, batchFiles

let private runFSharpScriptFromDirectory
    (workingDirectory: string)
    (scriptText: string)
    (category: MutationCategory)
    (runtimeIndex: string option)
    =
    let startInfo = ProcessStartInfo()
    startInfo.FileName <- "dotnet"
    startInfo.ArgumentList.Add("fsi")
    startInfo.ArgumentList.Add("--quiet")
    startInfo.WorkingDirectory <- workingDirectory
    startInfo.UseShellExecute <- false
    startInfo.RedirectStandardOutput <- true
    startInfo.RedirectStandardError <- true
    startInfo.RedirectStandardInput <- true

    let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariableName category
    match runtimeIndex with
    | Some index -> startInfo.Environment[selectorEnvironmentVariable] <- index
    | None -> startInfo.Environment.Remove(selectorEnvironmentVariable) |> ignore

    use fsiProcess = new Process()
    fsiProcess.StartInfo <- startInfo
    Assert.True(fsiProcess.Start(), "Expected F# Interactive to start.")
    let outputTask = fsiProcess.StandardOutput.ReadToEndAsync()
    let errorTask = fsiProcess.StandardError.ReadToEndAsync()
    fsiProcess.StandardInput.WriteLine(scriptText)
    fsiProcess.StandardInput.WriteLine(";;")
    fsiProcess.StandardInput.WriteLine("#quit;;")
    fsiProcess.StandardInput.Close()
    fsiProcess.WaitForExit()
    let output = outputTask.GetAwaiter().GetResult()
    let error = errorTask.GetAwaiter().GetResult()

    Assert.True(fsiProcess.ExitCode = 0, $"F# Interactive failed: {error}\nScript:\n{scriptText}")
    output.Trim()

let runFSharpScriptWithMutationIndex (scriptText: string) (category: MutationCategory) (runtimeIndex: string option) =
    runFSharpScriptFromDirectory Environment.CurrentDirectory scriptText category runtimeIndex

let runFSharpFileWithMutationIndex (scriptPath: string) (category: MutationCategory) (runtimeIndex: string option) =
    runFSharpScriptFromDirectory
        (Path.GetDirectoryName scriptPath)
        (File.ReadAllText scriptPath)
        category
        runtimeIndex
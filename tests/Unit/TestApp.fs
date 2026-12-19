module TestApp

open System
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open Sabota.VisitorTypes
open Sabota.WorkspaceTypes
open Xunit
open Sabota.Args
open Sabota.ArgsTypes
open Sabota.MultiError
open Sabota.MutationTypes
open Sabota.MutationCandidates
open Sabota.Files
open Sabota.FilesTypes
open Sabota.UnionDiscovery
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open FSharp.Compiler.Syntax

let private sourceParser = FSharpChecker.Create()

/// A record holding the paths of a simulated project environment.
type SimulatedEnvironment = {
    BaseDir : string
    TestProject : string
    SolutionRoot : string
    FileFs : string            // Convenience: head of Files (for backward compatibility)
    Files : string list        // List of created .fs (or other) file paths
    Directories : string list  // List of created directory paths
}

type TestApp =
    /// Parse a human-readable command-line string into a string array.
    /// Handles quoted arguments (double quotes) and unquoted tokens separated by whitespace.
    /// Example: "-t test.fsproj -s solution_root -f file.fs" |> TestApp.ParseCommandLine -> [|"-t"; "test.fsproj"; "-s"; "solution_root"; "-f"; "file.fs"|]
    static member ParseCommandLine (line : string) : string[] =
        let tokens = ResizeArray<string>()
        let len = line.Length

        let skipWhitespace pos =
            let mutable p = pos
            while p < len && System.Char.IsWhiteSpace line.[p] do
                p <- p + 1
            p

        let rec parseQuoted (pos : int) (sb : System.Text.StringBuilder) : string * int =
            if pos >= len then
                (sb.ToString(), pos)
            else
                match line.[pos] with
                | '"' ->
                    if pos + 1 < len && line.[pos + 1] = '"' then
                        sb.Append('"') |> ignore
                        parseQuoted (pos + 2) sb
                    else
                        (sb.ToString(), pos + 1)  // skip closing quote
                | _ ->
                    sb.Append(line.[pos]) |> ignore
                    parseQuoted (pos + 1) sb

        let rec parseUnquoted (pos : int) (sb : System.Text.StringBuilder) : string * int =
            if pos >= len || System.Char.IsWhiteSpace line.[pos] then
                (sb.ToString(), pos)
            else
                sb.Append(line.[pos]) |> ignore
                parseUnquoted (pos + 1) sb

        let rec loop pos =
            if pos >= len then ()
            else
                let pos = skipWhitespace pos
                if pos >= len then ()
                else
                    let (token, nextPos) =
                        if line.[pos] = '"' then
                            parseQuoted (pos + 1) (System.Text.StringBuilder())
                        else
                            parseUnquoted pos (System.Text.StringBuilder())
                    tokens.Add(token)
                    loop nextPos

        loop 0
        tokens.ToArray()

    /// Assert that an optional value equals the expected value.
    /// Returns the option for pipeline chaining.
    static member Assert_Option_Equal<'T when 'T : equality> (expected : 'T option) : 'T option -> 'T option =
        fun actual ->
            Assert.Equal(expected, actual)
            actual

    /// Unwrap a ParseResult Ok value, asserting on the Target field's size.
    /// Returns a function ParseResult -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsTarget_Size(expected : int) : ParseResult -> ParsedArgs =
        fun result ->
            match result with
            | Ok parsed ->
                match parsed.Target with
                | Some (Files files) ->
                    Assert.Equal(expected, files.Length)
                    parsed
                | Some (Directories dirs) ->
                    Assert.Equal(expected, dirs.Length)
                    parsed
                | None ->
                    Assert.Fail("Expected Some target, got None")
                    Unchecked.defaultof<ParsedArgs>
            | Error msg ->
                Assert.Fail($"Expected Ok, got Error: {msg}")
                Unchecked.defaultof<ParsedArgs>
            | Init _ ->
                Assert.Fail("Expected Ok, got Init")
                Unchecked.defaultof<ParsedArgs>
            | Help ->
                Assert.Fail("Expected Ok, got Help")
                Unchecked.defaultof<ParsedArgs>
            | Version ->
                Assert.Fail("Expected Ok, got Version")
                Unchecked.defaultof<ParsedArgs>

    /// Assert that the Target file list contains the expected items.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsTarget_Contains(expected : string list) : ParsedArgs -> ParsedArgs =
        fun parsed ->
            match parsed.Target with
            | Some (Files files) ->
                for e in expected do
                    Assert.True(List.contains e files, $"Expected '{e}' in files list")
                parsed
            | Some (Directories _) ->
                Assert.Fail("Expected File target")
                Unchecked.defaultof<ParsedArgs>
            | None ->
                Assert.Fail("Expected Some target, got None")
                Unchecked.defaultof<ParsedArgs>

    /// Assert that the Target directory list contains the expected items.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsDirectory_Contains(expected : string list) : ParsedArgs -> ParsedArgs =
        fun parsed ->
            match parsed.Target with
            | Some (Directories dirs) ->
                for e in expected do
                    Assert.True(List.contains e dirs, $"Expected '{e}' in directories list")
                parsed
            | Some (Files _) ->
                Assert.Fail("Expected Directory target")
                Unchecked.defaultof<ParsedArgs>
            | None ->
                Assert.Fail("Expected Some target, got None")
                Unchecked.defaultof<ParsedArgs>

    /// Assert that the parsed result is an Error containing the expected message substring.
    /// Returns a function ParseResult -> unit for pipeline chaining.
    static member Assert_ArgsError_Contains(expected : string) : ParseResult -> unit =
        fun result ->
            match result with
            | Error msg ->
                Assert.Contains(expected, msg)
            | Ok _ ->
                Assert.Fail("Expected Error, got Ok")
            | Init _ ->
                Assert.Fail("Expected Error, got Init")
            | Help ->
                Assert.Fail("Expected Error, got Help")
            | Version ->
                Assert.Fail("Expected Error, got Version")

    /// Assert the TestProject field matches the expected value.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsTestProject(expected : string option) : ParsedArgs -> ParsedArgs =
        fun parsed ->
            Assert.Equal(expected, parsed.TestProject)
            parsed

    /// Assert the SolutionRoot field matches the expected value.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsSolutionRoot(expected : string option) : ParsedArgs -> ParsedArgs =
        fun parsed ->
            Assert.Equal(expected, parsed.SolutionRoot)
            parsed

    /// Assert the ConfigPath field matches the expected value.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsConfigPath(expected : string option) : ParsedArgs -> ParsedArgs =
        fun parsed ->
            Assert.Equal(expected, parsed.ConfigPath)
            parsed

    /// Unwrap a ParseResult Ok value and assert that the Target field is None.
    /// Returns a function ParseResult -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsTarget_IsMissing() : ParseResult -> ParsedArgs =
        fun result ->
            match result with
            | Ok parsed ->
                Assert.Equal(None, parsed.Target)
                parsed
            | Error msg ->
                Assert.Fail($"Expected Ok, got Error: {msg}")
                Unchecked.defaultof<ParsedArgs>
            | Init _ ->
                Assert.Fail("Expected Ok, got Init")
                Unchecked.defaultof<ParsedArgs>
            | Help ->
                Assert.Fail("Expected Ok, got Help")
                Unchecked.defaultof<ParsedArgs>
            | Version ->
                Assert.Fail("Expected Ok, got Version")
                Unchecked.defaultof<ParsedArgs>

    /// Assert that the TestProject field is None.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsTestProject_IsMissing() : ParsedArgs -> ParsedArgs =
        fun parsed ->
            Assert.Equal(None, parsed.TestProject)
            parsed

    /// Assert that the SolutionRoot field is None.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_ArgsSolutionRoot_IsMissing() : ParsedArgs -> ParsedArgs =
        fun parsed ->
            Assert.Equal(None, parsed.SolutionRoot)
            parsed

    /// Assert that the parse result is the Init variant and return its parsed arguments.
    /// Returns a function ParseResult -> ParsedArgs for pipeline chaining.
    static member Assert_ParseResult_IsInit() : ParseResult -> ParsedArgs =
        fun result ->
            match result with
            | Init parsed -> parsed
            | Ok _ ->
                Assert.Fail("Expected Init, got Ok")
                Unchecked.defaultof<ParsedArgs>
            | Help ->
                Assert.Fail("Expected Init, got Help")
                Unchecked.defaultof<ParsedArgs>
            | Version ->
                Assert.Fail("Expected Init, got Version")
                Unchecked.defaultof<ParsedArgs>
            | Error msg ->
                Assert.Fail($"Expected Init, got Error: {msg}")
                Unchecked.defaultof<ParsedArgs>

    /// Assert that init discovery returns exactly the expected file paths.
    /// Returns a function ParsedArgs -> ParsedArgs for pipeline chaining.
    static member Assert_InitDiscoveryFiles_Equal(expected : string list) : ParsedArgs -> ParsedArgs =
        fun parsed ->
            let actual = discoverInitFiles parsed
            Assert.Equal<string list>(List.sort expected, List.sort actual)
            parsed

    /// Assert that union discovery returns exactly the expected cases.
    /// Returns a function string list -> DiscoveredUnionCase list for pipeline chaining.
    static member Assert_DiscoveredUnionCases_Equal(expected : DiscoveredUnionCase list) : string list -> DiscoveredUnionCase list =
        fun files ->
            let actual = discoverUnionCases files
            Assert.Equal<DiscoveredUnionCase list>(expected, actual)
            actual

    /// Assert that a config contains the expected custom mutation values and no name property.
    /// Returns a function string -> string for pipeline chaining (string is the config path).
    static member Assert_ConfigFile_CustomMutationValues_Equal(expected : (bool * string * string * string * string) list) : string -> string =
        fun configPath ->
            use document = JsonDocument.Parse(File.ReadAllText configPath)
            let actual =
                document.RootElement.GetProperty("customMutations").EnumerateArray()
                |> Seq.map (fun mutation ->
                    let mutable nameElement = Unchecked.defaultof<JsonElement>
                    Assert.False(mutation.TryGetProperty("name", &nameElement), "Expected custom mutation to omit the name property")
                    mutation.GetProperty("enabled").GetBoolean(),
                    mutation.GetProperty("original").GetString(),
                    mutation.GetProperty("replacement").GetString(),
                    mutation.GetProperty("description").GetString(),
                    mutation.GetProperty("survivorInterpretation").GetString())
                |> Seq.toList
            Assert.Equal<(bool * string * string * string * string) list>(expected, actual)
            configPath

    /// Assert that init preserves all config properties other than customMutations.
    /// Returns a function string -> string for pipeline chaining (string is the config path).
    static member Assert_ConfigFile_OtherProperties_Equal(expectedConfig : string) : string -> string =
        fun configPath ->
            let expected = JsonNode.Parse(expectedConfig).AsObject()
            let actual = JsonNode.Parse(File.ReadAllText configPath).AsObject()
            Assert.Equal(expected.Count, actual.Count)
            for KeyValue(name, expectedValue) in expected do
                if name <> "customMutations" then
                    Assert.True(actual.ContainsKey(name), $"Expected config property '{name}' to be preserved")
                    Assert.True(
                        JsonNode.DeepEquals(expectedValue, actual[name]),
                        $"Expected config property '{name}' to retain its value")
            configPath

    /// Assert that init did not create a new config file.
    /// Returns a function bool -> bool for pipeline chaining.
    static member Assert_ConfigNotCreated : bool -> bool =
        fun created ->
            Assert.False(created, "Expected init to retain the existing config file")
            created

    /// Assert that init created the config file.
    /// Returns a function bool -> bool for pipeline chaining.
    static member Assert_ConfigCreated : bool -> bool =
        fun created ->
            Assert.True(created, "Expected init to create the config file")
            created

    /// Assert that the parse result is the Help variant.
    /// Returns a function ParseResult -> unit for pipeline chaining.
    static member Assert_ParseResult_IsHelp() : ParseResult -> unit =
        fun result ->
            match result with
            | Help -> ()
            | Ok _ -> Assert.Fail("Expected Help, got Ok")
            | Init _ -> Assert.Fail("Expected Help, got Init")
            | Version -> Assert.Fail("Expected Help, got Version")
            | Error msg -> Assert.Fail($"Expected Help, got Error: {msg}")

    /// Assert that the parse result is the Version variant.
    /// Returns a function ParseResult -> unit for pipeline chaining.
    static member Assert_ParseResult_IsVersion() : ParseResult -> unit =
        fun result ->
            match result with
            | Version -> ()
            | Ok _ -> Assert.Fail("Expected Version, got Ok")
            | Init _ -> Assert.Fail("Expected Version, got Init")
            | Help -> Assert.Fail("Expected Version, got Help")
            | Error msg -> Assert.Fail($"Expected Version, got Error: {msg}")

    /// Assert that the simulated environment satisfies the minimal requirements for the application to run.
    /// Returns a function ParseResult -> unit for pipeline chaining.
    static member Assert_MinimalRequirementsMet() : ParseResult -> unit =
        fun result ->
            match result with
            | Ok _ -> ()
            | Error msg ->
                Assert.Fail($"Expected Ok, got Error: {msg}")
            | Init _ ->
                Assert.Fail("Expected Ok, got Init")
            | Help ->
                Assert.Fail("Expected Ok, got Help")
            | Version ->
                Assert.Fail("Expected Ok, got Version")

    /// Wrapper that calls checkPaths and converts the Result back to ParseResult for test compatibility.
    /// Returns a function that takes no additional arguments (curried from checkPaths' parameters).
    static member Validate(testProject : string) (solutionRoot : string) (target : FileTarget) : ParseResult =
        let result = validatePaths testProject solutionRoot target
        match result with
        | Result.Ok v -> Ok v
        | Result.Error (Sabota.MultiError.ValidationError msg) -> Error msg
        | Result.Error _ -> Error "Unexpected error"

    /// Validate paths through the supplied IO implementation and convert the result for test assertions.
    static member ValidateWithIO (io : Sabota.Types.IO.IO) (testProject : string) (solutionRoot : string) (target : FileTarget) : ParseResult =
        let result = validatePathsWithIO io testProject solutionRoot target
        match result with
        | Result.Ok v -> Ok v
        | Result.Error (Sabota.MultiError.ValidationError msg) -> Error msg
        | Result.Error _ -> Error "Unexpected error"

    /// Assert that a validate result is an Error containing the expected message substring.
    /// Returns a function ParseResult -> unit for pipeline chaining.
    static member Assert_ValidateError_Contains(expected : string) : ParseResult -> unit =
        fun result ->
            match result with
            | Error msg ->
                Assert.Contains(expected, msg)
            | Ok _ ->
                Assert.Fail("Expected Error, got Ok")
            | Init _ ->
                Assert.Fail("Expected Error, got Init")
            | Help ->
                Assert.Fail("Expected Error, got Help")
            | Version ->
                Assert.Fail("Expected Error, got Version")

    /// Create a simulated project environment with a test project file, a solution subdirectory, source files, and directories.
    /// Accepts the Stub data explicitly as parameters plus the base directory path (file content is hardcoded as it is not validated).
    /// Returns a record with the paths.
    /// Example:
    ///   let baseDir = TestApp.CreateSimulatedBaseDir()
    ///   let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, Stub.SolutionRootName, [Stub.FileFsName], [], baseDir)
    ///   try
    ///       validate env.TestProject env.SolutionRoot (File [env.FileFs])
    ///   finally
    ///       TestApp.CleanSimulatedEnvironment baseDir
    static member CreateSimulatedEnvironment(testProjectName : string, solutionRootName : string, fileNames : string list, directoryNames : string list, baseDir : string) : SimulatedEnvironment =
        let testPrj = Path.Combine(baseDir, testProjectName)
        let solutionRoot =
            if solutionRootName = "" then
                ""
            else
                let path = Path.Combine(baseDir, solutionRootName)
                Directory.CreateDirectory(path) |> ignore
                path

        let files =
            fileNames
            |> List.map (fun name ->
                TestApp.CreateFileWithContent(baseDir, name, "let x = 1")
            )

        let directories =
            directoryNames
            |> List.map (fun name ->
                let path = Path.Combine(baseDir, name)
                Directory.CreateDirectory(path) |> ignore
                path
            )

        TestApp.CreateFileWithContent(baseDir, testProjectName, "<Project/>") |> ignore

        {
            BaseDir = baseDir
            TestProject = testPrj
            SolutionRoot = solutionRoot
            FileFs = defaultArg (List.tryHead files) ""
            Files = files
            Directories = directories
        }

    /// Create a temporary base directory for simulated environments.
    /// Returns the path to the newly created empty directory.
    /// Example:
    ///   let baseDir = TestApp.CreateSimulatedBaseDir()
    static member CreateSimulatedBaseDir() : string =
        let baseDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())
        Directory.CreateDirectory(baseDir) |> ignore
        baseDir

    /// Write a file with custom content into an existing directory.
    /// Returns the full file path.
    /// Example:
    ///   let baseDir = TestApp.CreateSimulatedBaseDir()
    ///   let filePath = TestApp.CreateFileWithContent(baseDir, "test.fs", "let x = 1")
    static member CreateFileWithContent(baseDir : string, fileName : string, content : string) : string =
        let path = Path.Combine(baseDir, fileName)
        File.WriteAllText(path, content)
        path

    /// Returns the path to the sabota parent directory in the system temp folder.
    /// Example:
    ///   let sabotaDir = TestApp.GetSabotaDir()
    static member GetSabotaDir() : string =
        Path.Combine(Path.GetTempPath(), "sabota")

    /// Clean up a simulated project environment by deleting its base directory.
    /// Example:
    ///   let baseDir = TestApp.CreateSimulatedBaseDir()
    ///   let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, Stub.SolutionRootName, Stub.FileFsName, baseDir)
    ///   try
    ///       validate env.TestProject env.SolutionRoot (File [env.FileFs])
    ///   finally
    ///       TestApp.CleanSimulatedEnvironment baseDir
    static member CleanSimulatedEnvironment(baseDir : string) : unit =
        if Directory.Exists baseDir then
            Directory.Delete(baseDir, true)

    /// Temporarily change the current working directory and return a function to restore it.
    /// Returns a unit -> unit function that restores the original directory.
    /// Example:
    ///   let restore = TestApp.SetCurrentDirectory "/some/path"
    ///   try
    ///       // work with relative paths
    ///   finally
    ///       restore()
    static member SetCurrentDirectory(newDir : string) : unit -> unit =
        let originalDir = Environment.CurrentDirectory
        Environment.CurrentDirectory <- newDir
        (fun () -> Environment.CurrentDirectory <- originalDir)

    /// Create a nested directory tree with .fs files at specified relative paths.
    /// Each tuple is (relativeSubDir, fileName) where relativeSubDir can be "" for the root.
    /// Returns the list of absolute file paths created.
    /// Example:
    ///   let files = TestApp.CreateNestedFsFiles(baseDir, [("", "top.fs"); ("sub1", "mid.fs"); ("sub1/sub2", "deep.fs")])
    static member CreateNestedFsFiles(baseDir : string, entries : (string * string) list) : string list =
        entries
        |> List.map (fun (subDir, fileName) ->
            let path = Path.Combine(baseDir, subDir, fileName)
            let parent = defaultArg (Option.ofObj (Path.GetDirectoryName(path))) baseDir
            Directory.CreateDirectory(parent) |> ignore
            File.WriteAllText(path, "let x = 1")
            path
        )

    /// Assert that a list of file paths contains exactly the expected number of files.
    /// Returns a function string list -> string list for pipeline chaining.
    static member Assert_FileCount(expected : int) : string list -> string list =
        fun files ->
            Assert.Equal(expected, List.length files)
            files

    /// Assert that a list of file paths contains files with the expected names.
    /// Returns a function string list -> string list for pipeline chaining.
    static member Assert_FileNamesContain(expected : string list) : string list -> string list =
        fun files ->
            let names = files |> List.map (fun f -> defaultArg (Option.ofObj (Path.GetFileName(f))) "") |> List.sort
            for e in expected do
                Assert.True(List.contains e names, $"Expected '{e}' in file names")
            files

    /// Assert that a list of file paths does not contain a file with the given name.
    /// Returns a function string list -> string list for pipeline chaining.
    static member Assert_FileNamesNotContain(excluded : string) : string list -> string list =
        fun files ->
            let names = files |> List.map (fun f -> defaultArg (Option.ofObj (Path.GetFileName(f))) "")
            Assert.False(List.contains excluded names, $"Did not expect '{excluded}' in file names")
            files

    /// Assert that a MutationCategory is present in the given list of categories.
    /// Returns a function MutationCategory -> MutationCategory for pipeline chaining.
    static member Assert_Category_InList (categories : MutationCategory list) : MutationCategory -> MutationCategory =
        fun category ->
            Assert.True(List.contains category categories, $"Category {category} not in the list")
            category

    /// Assert that a mutation category matches the expected category.
    /// Returns a function MutationCategory -> MutationCategory for pipeline chaining.
    static member Assert_Category_Equal (expected : MutationCategory) : MutationCategory -> MutationCategory =
        fun category ->
            Assert.Equal(expected, category)
            category

    /// Assert that built-in selector mappings are correct, distinct, and separate from the custom selector.
    static member Assert_BuiltInMutationSelectorMappings (customSelectorName : string) (mappings : (MutationCategory * string) list) : unit =
        mappings
        |> List.iter (fun (category, expectedName) ->
            Assert.Equal(expectedName, getMutationSelectorEnvironmentVariableName category))

        let selectorNames = mappings |> List.map snd
        Assert.Equal(selectorNames.Length, selectorNames |> List.distinct |> List.length)
        Assert.DoesNotContain(customSelectorName, selectorNames)

    /// Assert that custom mutation kinds use the expected category and selector.
    static member Assert_CustomMutationKinds_UseSelector (expectedCategory : MutationCategory) (expectedSelector : string) (kinds : MutationKind list) : unit =
        let categories = kinds |> List.map getCategory
        Assert.All(categories, fun category -> Assert.Equal(expectedCategory, category))

        categories
        |> List.map getMutationSelectorEnvironmentVariableName
        |> fun selectorNames -> Assert.All(selectorNames, fun selector -> Assert.Equal(expectedSelector, selector))

    /// Assert that the built-in mutation kinds cover every case in their union type.
    static member Assert_MutationKind_Count_MatchesDefinition (kinds : MutationKind list) : unit =
        let definedKindCount = Microsoft.FSharp.Reflection.FSharpType.GetUnionCases(typeof<BuiltInMutation>).Length
        Assert.Equal(definedKindCount, kinds.Length)

    /// Assert that the mutation category type has exactly one more case than the built-in categories.
    static member Assert_MutationCategory_Count_IncludesCustomCategory (categories : MutationCategory list) : unit =
        let categoryCaseCount = Microsoft.FSharp.Reflection.FSharpType.GetUnionCases(typeof<MutationCategory>).Length
        Assert.Equal(categoryCaseCount, categories.Length + 1)

    /// Assert that mutation kinds map to the expected categories in order.
    static member Assert_MutationCategories_Equal (expected : MutationCategory list) (actual : MutationCategory list) : unit =
        Assert.Equal<MutationCategory list>(expected, actual)

    /// Assert that a MutationDefinition has non-empty Original and Replacement fields.
    /// Returns a function MutationDefinition -> MutationDefinition for pipeline chaining.
    static member Assert_Mutation_Definition_NonEmpty: MutationDefinition -> MutationDefinition =
        fun def ->
            Assert.False(String.IsNullOrEmpty def.Original, "Definition has empty Original")
            Assert.False(String.IsNullOrEmpty def.Replacement, "Definition has empty Replacement")
            def

    /// Assert that a mutation definition matches the expected definition.
    /// Returns a function MutationDefinition -> MutationDefinition for pipeline chaining.
    static member Assert_Mutation_Definition_Equal (expected : MutationDefinition) : MutationDefinition -> MutationDefinition =
        fun definition ->
            Assert.Equal(expected, definition)
            definition

    /// Assert that a custom mutation kind cannot be resolved without a matching definition.
    /// Returns a function MutationKind -> MutationKind for pipeline chaining.
    static member Assert_CustomMutationDefinition_Unregistered (customDefinitions : Map<string, MutationDefinition>) : MutationKind -> MutationKind =
        fun kind ->
            let error = Assert.Throws<ArgumentException>(fun () -> Sabota.MuationDefinitions.getDefinition customDefinitions kind |> ignore)
            Assert.Contains("does not have a registered definition", error.Message)
            kind

    /// Assert that a string label is non-empty.
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_Mutation_Label_NonEmpty: string -> string =
        fun label ->
            Assert.False(String.IsNullOrEmpty label, "Label is empty")
            label

    /// Assert that a mutation label matches the expected text.
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_Mutation_Label_Equal (expected : string) : string -> string =
        fun label ->
            Assert.Equal(expected, label)
            label

    /// Assert that a string contains the expected substring.
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_Contains (expected : string) : string -> string =
        fun actual ->
            Assert.Contains(expected, actual)
            actual

    /// Assert that a string does not contain the excluded substring.
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_NotContains (excluded : string) : string -> string =
        fun actual ->
            Assert.DoesNotContain(excluded, actual)
            actual

    /// Assert that report rows appear in the expected file and source-line order.
    /// Returns the report for pipeline chaining.
    static member Assert_ReportRows_Ordered (expectedRows : (string * int) list) : string -> string =
        fun report ->
            let rowPositions =
                expectedRows
                |> List.scan (fun searchFrom (file, line) ->
                    let filePosition = report.IndexOf($"<td class=\"file-cell\">{file}</td>", searchFrom, StringComparison.Ordinal)
                    Assert.True(filePosition >= 0, $"Expected a report row for {file} at line {line}.")
                    let linePosition = report.IndexOf($"<td class=\"line-cell\">{line}</td>", filePosition, StringComparison.Ordinal)
                    Assert.True(linePosition >= filePosition, $"Expected source line {line} after file {file}.")
                    linePosition + 1
                ) 0
                |> List.tail

            Assert.Equal<int list>(rowPositions |> List.sort, rowPositions)
            report

    /// Assert that an operation throws an ArgumentException containing each expected message fragment.
    static member Assert_ThrowErrors (operation : unit -> 'T) (expectedMessages : string list) : unit =
        let error = Assert.Throws<ArgumentException>(fun () -> operation() |> ignore)
        expectedMessages |> List.iter (fun expected -> Assert.Contains(expected, error.Message))

    /// Assert that a MutationResult has the expected MutationId.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_MutationId_Equal (expected : int) : MutationResult -> MutationResult =
        fun result ->
            Assert.Equal(expected, result.MutationId)
            result

    /// Assert that a MutationResult has the expected MutationType.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_Type_Equal (expected : BuiltInMutation) : MutationResult -> MutationResult =
        fun result ->
            Assert.Equal(BuiltIn expected, result.MutationType)
            result

    /// Assert that a MutationResult has the expected File path.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_File_Equal (expected : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.Equal(expected, result.File)
            result

    /// Assert that a mutation candidate covers the expected source expression.
    /// Returns the candidate for pipeline chaining.
    static member Assert_MutationCandidate_Expression_Equal (source : string) (expected : string) : Mutation -> Mutation =
        fun candidate ->
            let sourceLine = source.Split('\n')[candidate.Range.StartLine - 1]
            let expression = sourceLine.Substring(candidate.Range.StartColumn, candidate.Range.EndColumn - candidate.Range.StartColumn)
            Assert.Equal(expected, expression)
            candidate

    /// Assert that a MutationResult has the expected source range.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_Range_Equal expected : MutationResult -> MutationResult =
        fun result ->
            Assert.Equal(expected, result.Range)
            result

    /// Assert that a MutationResult has the expected original and mutated text.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_OriginalAndMutated_Equal (original : string) (mutated : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.Equal(original, result.Original)
            Assert.Equal(mutated, result.Mutated)
            result

    /// Assert that a MutationResult Outcome has the expected Status.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_OutcomeStatus_Equal (expected : MutationStatus) : MutationResult -> MutationResult =
        fun result ->
            Assert.Equal(expected, result.Outcome.Status)
            result

    /// Assert that a MutationResult PreviewOriginal is non-empty.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_PreviewOriginal_NonEmpty: MutationResult -> MutationResult =
        fun result ->
            Assert.NotEmpty(result.PreviewOriginal)
            result

    /// Assert that a MutationResult PreviewMutated is non-empty.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_PreviewMutated_NonEmpty: MutationResult -> MutationResult =
        fun result ->
            Assert.NotEmpty(result.PreviewMutated)
            result

    /// Assert that a MutationResult Link is non-empty.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_Link_NonEmpty: MutationResult -> MutationResult =
        fun result ->
            Assert.NotEmpty(result.Link)
            result

    /// Assert that a MutationResult Link contains the expected substring.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_Link_Contains (expected : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.Contains(expected, result.Link)
            result

    /// Assert that a MutationResult PreviewOriginal contains the expected substring.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_PreviewOriginal_Contains (expected : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.Contains(expected, result.PreviewOriginal)
            result

    /// Assert that a MutationResult PreviewMutated contains the expected substring.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_PreviewMutated_Contains (expected : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.Contains(expected, result.PreviewMutated)
            result

    /// Assert that the mutated preview does not contain the excluded text.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_PreviewMutated_NotContain (excluded : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.DoesNotContain(excluded, result.PreviewMutated)
            result

    /// Assert that neither MutationResult preview contains the excluded text.
    /// Returns a function MutationResult -> MutationResult for pipeline chaining.
    static member Assert_MutationResult_Previews_NotContain (excluded : string) : MutationResult -> MutationResult =
        fun result ->
            Assert.DoesNotContain(excluded, result.PreviewOriginal)
            Assert.DoesNotContain(excluded, result.PreviewMutated)
            result

    /// Assert that a MutationResult preserves the original mutation values and includes the expected preview.
    static member Assert_Mutation_Result (original : Mutation) (result : MutationResult) (preview : string) : MutationResult =
        Assert.Equal(original.Id, result.MutationId)
        Assert.Equal(original.Original, result.Original)
        Assert.Equal(original.Replacement, result.Mutated)
        Assert.Contains(preview, result.PreviewOriginal)
        result

    /// Verify that rewritten candidate locations have the expected activation IDs.
    static member Assert_ActivationIds (expected : int list) (rewrittenFile : Sabota.DiagnosticTypes.RewrittenSourceWithLocations) : unit =
        Assert.Equal<int list>(expected, rewrittenFile.CandidateLocations |> List.map _.ActivationId)

    /// Assert the attribution of a diagnostic at a rewritten candidate location.
    static member Assert_Diagnostic_Attribution
        (expectedAttribution : Sabota.CompilerDiagnosticsTypes.CompilerDiagnosticAttribution)
        (sourceMap : Sabota.DiagnosticTypes.RewrittenMutationSourceMap)
        (location : Sabota.DiagnosticTypes.RewrittenCandidateLocation)
        : unit =
        TestApp.Assert_Diagnostic_At_Offset expectedAttribution sourceMap location.StartOffset

    /// Assert the attribution of a diagnostic at an offset in rewritten source.
    static member Assert_Diagnostic_At_Offset
        (expectedAttribution : Sabota.CompilerDiagnosticsTypes.CompilerDiagnosticAttribution)
        (sourceMap : Sabota.DiagnosticTypes.RewrittenMutationSourceMap)
        (sourceOffset : int)
        : unit =
        let prefix = sourceMap.RewrittenSource.Source.Substring(0, sourceOffset)
        let line = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
        let column = sourceOffset - prefix.LastIndexOf('\n')
        let diagnostic : Sabota.CompilerDiagnosticsTypes.CompilerDiagnostic =
            { FilePath = sourceMap.File
              StartLine = line
              StartColumn = column
              EndLine = None
              EndColumn = None
              Severity = "error"
              Code = "FS0001"
              Message = "Test diagnostic."
              RawText = $"{sourceMap.File}({line},{column}): error FS0001: Test diagnostic." }

        let attribution =
            Sabota.Diagnostic.attributeCompilerDiagnostic Environment.CurrentDirectory [ sourceMap ] diagnostic

        Assert.Equal(expectedAttribution, attribution)

    /// Assert that a diagnostic at a candidate location is ambiguous with an additional runtime index.
    static member Assert_Ambiguous_Diagnostic_Attribution
        (sourceMap : Sabota.DiagnosticTypes.RewrittenMutationSourceMap)
        (location : Sabota.DiagnosticTypes.RewrittenCandidateLocation)
        (additionalActivationId : int)
        : unit =
        let ambiguousSourceMap =
            { sourceMap with
                RewrittenSource =
                    { sourceMap.RewrittenSource with
                        CandidateLocations =
                            location
                            :: [ { location with ActivationId = additionalActivationId } ] } }

        TestApp.Assert_Diagnostic_Attribution
            (Sabota.CompilerDiagnosticsTypes.AmbiguousDiagnostic
                $"Diagnostic location overlaps runtime indexes {location.ActivationId}, {additionalActivationId}.")
            ambiguousSourceMap
            location

    /// Assert that a diagnostic at a rewritten candidate location is attributed to that candidate.
    static member Assert_Diagnostic
        (sourceMap : Sabota.DiagnosticTypes.RewrittenMutationSourceMap)
        (location : Sabota.DiagnosticTypes.RewrittenCandidateLocation)
        : unit =
        TestApp.Assert_Diagnostic_Attribution
            (Sabota.CompilerDiagnosticsTypes.AttributedToCandidate location.ActivationId)
            sourceMap
            location

    /// Assert that a rewritten candidate location's generated expression contains the expected text.
    static member Assert_locationExpression
        (location : Sabota.DiagnosticTypes.RewrittenCandidateLocation)
        (expected : string)
        (rewrittenFile : Sabota.DiagnosticTypes.RewrittenSourceWithLocations)
        : unit =
        let generatedExpression = location.GetGeneratedExpression rewrittenFile.Source
        Assert.Contains(expected, generatedExpression)

    /// Assert that the candidates list contains exactly one mutation of the given Kind.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_MutationKind_Has (kind : BuiltInMutation) : Mutation list -> Mutation list =
        fun candidates ->
            let count = candidates |> List.fold (fun acc c -> if c.Kind = BuiltIn kind then acc + 1 else acc) 0
            Assert.Equal(1, count)
            candidates

    /// Assert that the candidates list contains at least one mutation of the given Kind.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_MutationKind_Contains (kind : BuiltInMutation) : Mutation list -> Mutation list =
        fun candidates ->
            let count = candidates |> List.fold (fun acc c -> if c.Kind = BuiltIn kind then acc + 1 else acc) 0
            Assert.True(count >= 1, $"Expected at least 1 candidate of kind {kind}, found {count}")
            candidates

    /// Assert that the candidates list contains exactly one custom mutation with the given name.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_CustomMutationKind_Has (name : string) : Mutation list -> Mutation list =
        fun candidates ->
            let kind = MutationKind.Custom name
            let count = candidates |> List.fold (fun acc candidate -> if candidate.Kind = kind then acc + 1 else acc) 0
            Assert.Equal(1, count)
            candidates

    /// Assert that the candidates list contains the expected count of mutations with the given custom name.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_CustomMutationKind_Count (name : string) (expected : int) : Mutation list -> Mutation list =
        fun candidates ->
            let kind = MutationKind.Custom name
            let count = candidates |> List.fold (fun acc candidate -> if candidate.Kind = kind then acc + 1 else acc) 0
            Assert.Equal(expected, count)
            candidates

    /// Assert that the candidates list contains exactly the expected count of mutations of the given Kind.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_MutationKind_Count (kind : BuiltInMutation) (expected : int) : Mutation list -> Mutation list =
        fun candidates ->
            let count = candidates |> List.fold (fun acc c -> if c.Kind = BuiltIn kind then acc + 1 else acc) 0
            Assert.Equal(expected, count)
            candidates

    /// Assert that the candidates list is empty (no mutation candidates found).
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_NoCandidates : Mutation list -> Mutation list =
        fun candidates ->
            Assert.Empty(candidates)
            candidates

    /// Assert that all candidates have the expected file path.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_AllCandidatesFile (expected : string) : Mutation list -> Mutation list =
        fun candidates ->
            Assert.True(List.forall (fun c -> c.File = expected) candidates, $"Expected all candidates to have file '{expected}'")
            candidates

    /// Assert that a category discovery preserves the original file and source for the expected candidates.
    static member Assert_OriginalCandidates
        (file : string)
        (source : string)
        (categoryDiscovery : MutationCategoryDiscovery)
        (expectedCandidates : Mutation list)
        : unit =
        Assert.Equal(1, categoryDiscovery.Files.Length)
        let fileDiscovery = List.head categoryDiscovery.Files
        Assert.Equal(file, fileDiscovery.File)
        Assert.Equal(source, fileDiscovery.Source)
        Assert.Equal<Mutation list>(expectedCandidates, fileDiscovery.Candidates)

    /// Assert that candidates are partitioned into the requested category without changing their source metadata.
    static member Assert_PartitionedCategory_Candidates
        (file : string)
        (source : string)
        (candidates : Mutation list)
        (categoryDiscoveries : MutationCategoryDiscovery list)
        (category : MutationCategory)
        : unit =
        let categoryDiscovery =
            categoryDiscoveries
            |> List.find (fun discovery -> discovery.Category = category)
        let categoryCandidates =
            candidates
            |> List.filter (fun candidate -> getCategory candidate.Kind = category)
        TestApp.Assert_OriginalCandidates file source categoryDiscovery categoryCandidates

    /// Assert that a category discovery uses the expected selector and contains the expected mutation kinds.
    static member Assert_Category_SelectorAndMutationKinds
        (expectedSelector : string)
        (expectedKinds : MutationKind list)
        (categoryDiscoveries : MutationCategoryDiscovery list)
        (category : MutationCategory)
        : unit =
        let categoryDiscovery =
            categoryDiscoveries
            |> List.find (fun item -> item.Category = category)

        let actualKinds =
            categoryDiscovery.Files
            |> List.collect _.Candidates
            |> List.map _.Kind

        Assert.Equal(expectedSelector, getMutationSelectorEnvironmentVariableName categoryDiscovery.Category)
        Assert.Equal<MutationKind list>(expectedKinds, actualKinds)

    /// Assert activation IDs assigned to the candidates in a category discovery.
    static member Assert_ActivationIds_From_DiscoveryList
        (expectedActivationIds : int list)
        (categoryDiscoveries : MutationCategoryDiscovery list)
        (category : MutationCategory)
        : unit =
        let categoryDiscovery =
            categoryDiscoveries
            |> List.find (fun discovery -> discovery.Category = category)

        let actualActivationIds =
            categoryDiscovery.Files
            |> Sabota.Workspace.assignActivationIds
            |> List.collect _.Candidates
            |> List.map _.ActivationId

        Assert.Equal<int list>(expectedActivationIds, actualActivationIds)

    /// Parse F# source code into a ParsedInput (parse tree) using the F# compiler service.
    /// Example:
    ///   let parsed = TestApp.parseSource "let x = 1"
    static member parseSource (source: string) : ParsedInput =
        let virtualFile = "temp.fs"
        let parsingOptions =
            { FSharpParsingOptions.Default with SourceFiles = [| virtualFile |] }
        let parseResult =
            sourceParser.ParseFile(
                virtualFile,
                SourceText.ofString source,
                parsingOptions)
            |> Async.RunSynchronously
        parseResult.ParseTree

    /// Assert that rewritten F# source parses without diagnostics.
    static member Assert_CanParse (rewrittenSource : string) (file : string) : unit =
        let parsingOptions =
            { FSharpParsingOptions.Default with SourceFiles = [| file |] }
        let parseResult =
            sourceParser.ParseFile(file, SourceText.ofString rewrittenSource, parsingOptions)
            |> Async.RunSynchronously
        Assert.Empty(parseResult.Diagnostics)

    /// Generate the enriched mutation of the requested kind from source text.
    static member GenerateMutation (source : string) (file : string) (mutationKind : MutationKind) : Mutation =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories file
        |> List.find (fun candidate -> candidate.Kind = mutationKind)
        |> Sabota.MuationDefinitions.enrich Map.empty

    /// Generate enriched mutations of the requested kinds from source text.
    static member GenerateMutations (source : string) (file : string) (mutationKinds : MutationKind list) : Mutation list =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories file
        |> List.filter (fun candidate -> List.contains candidate.Kind mutationKinds)
        |> List.map (Sabota.MuationDefinitions.enrich Map.empty)

    /// Assert that an equality candidate reports only its operator while retaining its full comparison mutation-site span.
    static member Assert_EqualitySpans
        (sourceSlice : string -> range -> string)
        (source : string)
        (kind : BuiltInMutation)
        (operatorText : string)
        : string =
        let candidate =
            source
            |> TestApp.parseSource
            |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
            |> List.find (fun candidate -> candidate.Kind = BuiltIn kind)

        Assert.Equal(operatorText, sourceSlice source candidate.Range)

        match candidate.MutationSiteRange with
        | Some comparisonRange ->
            let comparisonSource = sourceSlice source comparisonRange
            Assert.True(comparisonSource.Length > operatorText.Length)
            Assert.Contains(operatorText, comparisonSource)
            Assert.Contains("x", comparisonSource)
            Assert.Contains("y", comparisonSource)
            comparisonSource
        | None ->
            Assert.Fail("Expected the equality candidate to retain its full comparison range.")
            ""

    /// Generate custom mutations from definitions and union-case source files.
    static member GenerateCustomMutations
        (definitions : Map<string, MutationDefinition>)
        (unionCaseFiles : string list)
        (sourceFile : string)
        (allowedCategories : MutationCategory list)
        : Mutation list =
        let unionCases = Sabota.UnionDiscovery.discoverUnionCases unionCaseFiles
        Sabota.Discovery.getUnionCasesCandidates definitions unionCases sourceFile allowedCategories

    /// Assert that a file's content contains the expected substring.
    /// Returns a function string -> string for pipeline chaining (string is the file path).
    static member Assert_FileContent_Contains (expected : string) : string -> string =
        fun filePath ->
            let content = File.ReadAllText(filePath)
            Assert.Contains(expected, content)
            filePath

    /// Assert that a file's content does not contain the expected substring.
    /// Returns a function string -> string for pipeline chaining (string is the file path).
    static member Assert_FileContent_NotContains (excluded : string) : string -> string =
        fun filePath ->
            let content = File.ReadAllText(filePath)
            Assert.DoesNotContain(excluded, content)
            filePath

    /// Assert that a file's content equals the expected string exactly.
    /// Returns a function string -> string for pipeline chaining (string is the file path).
    static member Assert_FileContent_Equal (expected : string) : string -> string =
        fun filePath ->
            let content = File.ReadAllText(filePath)
            Assert.Equal(expected, content)
            filePath

    /// Assert that a directory exists.
    /// Returns a function string -> string for pipeline chaining (string is the directory path).
    static member Assert_Directory_Exists : string -> string =
        fun dirPath ->
            Assert.True(Directory.Exists(dirPath), $"Expected directory to exist: {dirPath}")
            dirPath

    /// Assert that a directory does not exist.
    /// Returns a function string -> string for pipeline chaining (string is the directory path).
    static member Assert_Directory_NotExists : string -> string =
        fun dirPath ->
            Assert.False(Directory.Exists(dirPath), $"Expected directory to not exist: {dirPath}")
            dirPath

    /// Assert that a string contains the expected substring (general purpose).
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_String_Contains (expected : string) : string -> string =
        fun value ->
            Assert.Contains(expected, value)
            value

    /// Assert that a file exists.
    /// Returns a function string -> string for pipeline chaining (string is the file path).
    static member Assert_File_Exists : string -> string =
        fun filePath ->
            Assert.True(File.Exists(filePath), $"Expected file to exist: {filePath}")
            filePath

    /// Assert that the enriched candidate's Original field matches the expected value.
    /// Returns a function Mutation -> Mutation for pipeline chaining.
    static member Assert_Enriched_Original (expected : string) : Mutation -> Mutation =
        fun candidate ->
            Assert.Equal(expected, candidate.Original)
            candidate

    /// Assert that the enriched candidate's Replacement field matches the expected value.
    /// Returns a function Mutation -> Mutation for pipeline chaining.
    static member Assert_Enriched_Replacement (expected : string) : Mutation -> Mutation =
        fun candidate ->
            Assert.Equal(expected, candidate.Replacement)
            candidate

    /// Assert that the enriched candidate's SurvivorInterpretation matches the expected value.
    /// Returns a function Mutation -> Mutation for pipeline chaining.
    static member Assert_Enriched_SurvivorInterpretation (expected : string) : Mutation -> Mutation =
        fun candidate ->
            Assert.Equal(expected, candidate.SurvivorInterpretation)
            candidate

    /// Assert that the enriched candidate's metadata fields are preserved.
    /// Returns a function Mutation -> Mutation for pipeline chaining.
    static member Assert_Enriched_Metadata_Preserved (originalCandidate : Mutation) : Mutation -> Mutation =
        fun enriched ->
            Assert.Equal(originalCandidate.File, enriched.File)
            Assert.Equal(originalCandidate.Kind, enriched.Kind)
            Assert.Equal(originalCandidate.Id, enriched.Id)
            Assert.Equal(originalCandidate.Range, enriched.Range)
            enriched

    /// Create a mutation test environment: a temp directory with a .fs file containing the given source,
    /// parsed and enriched candidate for the specified MutationKind.
    /// Returns a tuple of (baseDir, filePath, enrichedCandidate) for use in the test.
    /// The caller is responsible for cleaning up baseDir.
    /// Example:
    ///   let baseDir, filePath, candidate = TestApp.CreateMutationTestEnv("let flag = true", TrueToFalse)
    ///   try
    ///       applyMutation candidate
    ///       filePath |> TestApp.Assert_FileContent_Contains "false"
    ///   finally
    ///       TestApp.CleanSimulatedEnvironment baseDir
    static member CreateMutationTestEnv(source : string, kind : BuiltInMutation) : string * string * Mutation =
        let baseDir = TestApp.CreateSimulatedBaseDir()
        let filePath = TestApp.CreateFileWithContent(baseDir, "test.fs", source)
        let parsed = TestApp.parseSource source
        let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories filePath parsed
        let candidate = candidates |> List.find (fun c -> c.Kind = BuiltIn kind)
        let enriched = Sabota.MuationDefinitions.enrich Map.empty candidate
        (baseDir, filePath, enriched)

    /// Create a source directory structure for copy directory recursive tests.
    /// Accepts a list of (relativeSubDir, fileName, content) tuples for files and a list of directory names to create.
    /// Returns a tuple of (srcDir, tgtDir) where tgtDir is the sibling target path.
    /// Example:
    ///   let srcDir, tgtDir = TestApp.CreateCopyDirectoryStructure(baseDir, "source", [(".git", "config", "git"); ("src", "Module.fs", "module")], [])
    static member CreateCopyDirectoryStructure(baseDir : string, srcName : string, files : (string * string * string) list, directories : string list) : string * string =
        let srcDir = Path.Combine(baseDir, srcName)
        let tgtDir = Path.Combine(baseDir, "target")
        // Create all directories first
        directories
        |> List.iter (fun dirName ->
            let path = Path.Combine(srcDir, dirName)
            Directory.CreateDirectory(path) |> ignore
        )
        // Create files with their subdirectories
        files
        |> List.iter (fun (subDir, fileName, content) ->
            let path = Path.Combine(srcDir, subDir, fileName)
            let parent = defaultArg (Option.ofObj (Path.GetDirectoryName(path))) srcDir
            Directory.CreateDirectory(parent) |> ignore
            File.WriteAllText(path, content)
        )
        (srcDir, tgtDir)

    /// Check whether a file path passes through an excluded build directory.
    /// Splits the path on '/' and '\' and checks if any component matches the excluded set (case-insensitive).
    /// Returns true if the file is excluded, false otherwise.
    static member isExcludedFile (file : string) : bool =
        let parts = file.Split([|'\\'; '/'|], System.StringSplitOptions.RemoveEmptyEntries)
        parts |> Array.exists (fun part -> Stub.ExcludedBuildDirs.Contains(part.ToLower()))

    /// Assert that a file path is excluded (passes through an excluded build directory).
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_IsExcludedFile : string -> string =
        fun file ->
            Assert.True(TestApp.isExcludedFile(file), $"Expected '{file}' to be excluded")
            file

    /// Assert that a file path is included (does not pass through an excluded build directory).
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_IsIncluded : string -> string =
        fun file ->
            Assert.False(TestApp.isExcludedFile(file), $"Expected '{file}' to be included")
            file

    /// Assert that dot-prefixed directories were not copied to the target directory.
    /// Returns a function string -> string for pipeline chaining (string is the target directory path).
    static member Assert_Copy_SkipsDotPrefixed (dotDirs : string list) : string -> string =
        fun tgtDir ->
            for dir in dotDirs do
                let path = Path.Combine(tgtDir, dir)
                Assert.False(Directory.Exists(path), $"Expected '{dir}' to not be copied")
            tgtDir

    /// Assert that a resolved path is absolute (normalized, no .. components).
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_Path_IsAbsolute : string -> string =
        fun path ->
            Assert.True(Path.IsPathRooted(path), $"Expected path to be absolute: {path}")
            path

    /// Assert that a resolved path does not contain '..' components.
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_Path_NoDotDot : string -> string =
        fun path ->
            Assert.False(path.Contains(".."), $"Expected path to not contain '..': {path}")
            path

    /// Assert that a resolved path equals the expected absolute path.
    /// Returns a function string -> string for pipeline chaining.
    static member Assert_Path_Equal (expected : string) : string -> string =
        fun actual ->
            Assert.Equal(expected, actual)
            actual

    /// Assert that config loading fails and return the thrown error.
    static member Assert_ConfigLoad_Fails (configPath : string) : exn =
        Assert.Throws<Sabota.ConfigJson.ConfigLoadException>(fun () -> Sabota.Config.loadConfig configPath |> ignore)

    /// Assert that a config loading error contains the expected text.
    /// Returns the error for pipeline chaining.
    static member Assert_ConfigLoad_Error_Contains(expected : string) : exn -> exn =
        fun error ->
            Assert.Contains(expected, error.Message)
            error

    /// Assert that config settings pass validation and return the normalized values.
    static member Assert_ConfigResolve_Success (result : Result<ConfigDefaults, MultiError>) : ConfigDefaults =
        match result with
        | Result.Ok config -> config
        | Result.Error error ->
            Assert.Fail($"Expected config settings to be valid, got {error}")
            Unchecked.defaultof<ConfigDefaults>

    /// Assert that config validation fails with a message containing the expected text.
    static member Assert_ConfigResolve_Error_Contains(expected : string) : Result<ConfigDefaults, MultiError> -> Result<ConfigDefaults, MultiError> =
        fun result ->
            match result with
            | Result.Error (ValidationError message) ->
                Assert.Contains(expected, message)
                result
            | Result.Error error ->
                Assert.Fail($"Expected a config validation error, got {error}")
                result
            | Result.Ok _ ->
                Assert.Fail("Expected config path resolution to fail")
                result

    /// Assert that config validation fails because the test project is missing.
    static member Assert_RequiredSettings_MissingTestProject (result : Result<ConfigDefaults, MultiError>) : Result<ConfigDefaults, MultiError> =
        match result with
        | Result.Error (MissingTestProject message) ->
            Assert.Contains("Missing required argument", message)
            result
        | Result.Error error ->
            Assert.Fail($"Expected a missing test project error, got {error}")
            result
        | Result.Ok _ ->
            Assert.Fail("Expected required settings validation to fail")
            result

    /// Assert that config validation fails because the solution root is missing.
    static member Assert_RequiredSettings_MissingSolutionRoot (result : Result<ConfigDefaults, MultiError>) : Result<ConfigDefaults, MultiError> =
        match result with
        | Result.Error (MissingSolutionRoot message) ->
            Assert.Contains("Missing required argument", message)
            result
        | Result.Error error ->
            Assert.Fail($"Expected a missing solution root error, got {error}")
            result
        | Result.Ok _ ->
            Assert.Fail("Expected required settings validation to fail")
            result


    /// Assert that a ConfigDefaults record has the expected TestProject path.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_TestProject (expected : string) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.Equal(expected, config.TestProject)
            config

    /// Assert that a ConfigDefaults record has the expected SolutionRoot path.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_SolutionRoot (expected : string) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.Equal(expected, config.SolutionRoot)
            config

    /// Assert that a ConfigDefaults record has the expected File option.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_File (expected : string option) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.Equal(expected, config.File)
            config

    /// Assert that a ConfigDefaults record has the expected Directory option.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_Directory (expected : string option) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.Equal(expected, config.Directory)
            config

    /// Assert that a ConfigDefaults record has the expected test timeout in seconds.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_TimeoutSeconds (expected : int) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.Equal(expected, config.TimeoutSeconds)
            config

    /// Assert that a ConfigDefaults record has the expected number of categories.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_Categories_Count (expected : int) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.Equal(expected, List.length config.Categories)
            config

    /// Assert that a ConfigDefaults record contains the expected enabled categories.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_Categories_Equal (expected : MutationCategory list) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.True(Set.ofList expected = Set.ofList config.Categories, "Enabled config categories did not match")
            config

    /// Assert that a ConfigDefaults record's categories contain the expected category.
    /// Returns a function MutationCategory -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_Categories_Contains (category : MutationCategory) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.True(List.contains category config.Categories, $"Expected category {category} in config categories")
            config

    /// Assert that a ConfigDefaults record has the expected custom mutation definitions.
    /// Returns a function ConfigDefaults -> ConfigDefaults for pipeline chaining.
    static member Assert_Config_CustomMutations_Equals (expected : Map<string, Sabota.MutationTypes.MutationDefinition>) : ConfigDefaults -> ConfigDefaults =
        fun config ->
            Assert.True((expected = config.CustomMutations), "Custom mutation definitions did not match")
            config

    /// Assert that an external process exceeded its configured timeout.
    /// Returns a function ProcessExecutionOutcome -> ProcessExecutionOutcome for pipeline chaining.
    static member Assert_ProcessOutcome_TimedOut : ProcessExecutionOutcome -> ProcessExecutionOutcome =
        fun outcome ->
            match outcome with
            | ProcessTimedOut _ -> outcome
            | other ->
                Assert.Fail($"Expected a timed-out process, got {other}")
                other

    /// Assert that a test process timeout becomes the timed-out runner result.
    /// Returns a function TestRunnerOutcome -> TestRunnerOutcome for pipeline chaining.
    static member Assert_TestRunnerOutcome_TimedOut : RunnerOutcome -> RunnerOutcome =
        fun outcome ->
            Assert.Equal(OutcomeTestsTimedOut, outcome)
            outcome

    /// Assert that a timed out build process is classified as a build timeout.
    /// Returns the TestRunnerOutcome for pipeline chaining.
    static member Assert_BuildProcessOutcome_TimedOut : RunnerOutcome option -> RunnerOutcome =
        fun outcome ->
            match outcome with
            | Some OutcomeBuildTimedOut -> OutcomeBuildTimedOut
            | Some other ->
                Assert.Fail($"Expected a build timeout, got {other}")
                Unchecked.defaultof<RunnerOutcome>
            | None ->
                Assert.Fail("Expected a build timeout, but the build succeeded")
                Unchecked.defaultof<RunnerOutcome>

    /// Assert that a mutation outcome has the expected status.
    /// Returns a function MutationOutcome -> MutationOutcome for pipeline chaining.
    static member Assert_MutationOutcome_Status_Equal (expected : MutationStatus) : MutationOutcome -> MutationOutcome =
        fun outcome ->
            Assert.Equal(expected, outcome.Status)
            outcome

    /// Assert that a mutation outcome has the expected interpretation.
    /// Returns the MutationOutcome for pipeline chaining.
    static member Assert_MutationOutcome_Interpretation_Equal (expected : string) : MutationOutcome -> MutationOutcome =
        fun outcome ->
            Assert.Equal(expected, outcome.Interpretation)
            outcome

    /// Assert that a MutationDiscoverySummary has the expected total number of files.
    /// Returns a function MutationDiscoverySummary -> MutationDiscoverySummary for pipeline chaining.
    static member Assert_Discovery_TotalFiles (expected : int) : DiscoverySummary -> DiscoverySummary =
        fun summary ->
            Assert.Equal(expected, summary.TotalFiles)
            summary

    /// Assert that a MutationDiscoverySummary has the expected total number of mutations.
    /// Returns a function MutationDiscoverySummary -> MutationDiscoverySummary for pipeline chaining.
    static member Assert_Discovery_TotalMutations (expected : int) : DiscoverySummary -> DiscoverySummary =
        fun summary ->
            Assert.Equal(expected, summary.TotalMutations)
            summary

    /// Assert that a MutationDiscoverySummary has at least the expected number of mutations.
    /// Returns a function MutationDiscoverySummary -> MutationDiscoverySummary for pipeline chaining.
    static member Assert_Discovery_TotalMutations_AtLeast (expected : int) : DiscoverySummary -> DiscoverySummary =
        fun summary ->
            Assert.True(summary.TotalMutations >= expected, $"Expected at least {expected} mutations, found {summary.TotalMutations}")
            summary

    /// Assert that a MutationDiscoverySummary's file list contains an entry for the expected file.
    /// Returns a function MutationDiscoverySummary -> MutationDiscoverySummary for pipeline chaining.
    static member Assert_Discovery_FileExists (expectedFile : string) : DiscoverySummary -> DiscoverySummary =
        fun summary ->
            let found = summary.Files |> List.exists (fun fs -> fs.File = expectedFile)
            Assert.True(found, $"Expected file '{expectedFile}' in discovery summary")
            summary

    /// Assert that a FileMutationSummary has the expected mutation count.
    /// Returns a function FileMutationSummary -> FileMutationSummary for pipeline chaining.
    static member Assert_FileMutation_Count (expected : int) : FileMutationSummary -> FileMutationSummary =
        fun fs ->
            Assert.Equal(expected, fs.MutationCount)
            fs

    /// Assert that a Mutation list has the expected number of candidates.
    /// Returns a function Mutation list -> Mutation list for pipeline chaining.
    static member Assert_Candidates_Count (expected : int) : Mutation list -> Mutation list =
        fun candidates ->
            Assert.Equal(expected, List.length candidates)
            candidates

    /// Assert that candidate IDs are unique and sequential, starting at 1.
    /// Returns the candidates for pipeline chaining.
    static member Assert_CandidateIds_AreUniqueAndSequential : Mutation list -> Mutation list =
        fun candidates ->
            let ids = candidates |> List.map _.Id
            Assert.Equal<int list>([ 1 .. List.length candidates ], ids)
            candidates

    /// Assert that candidates cover the expected source expressions.
    /// Returns the candidates for pipeline chaining.
    static member Assert_CandidateExpressions
        (sourceSlice : string -> range -> string)
        (source : string)
        (expectedExpressions : string list)
        : Mutation list -> Mutation list =
        fun candidates ->
            let expressions = candidates |> List.map (fun candidate -> sourceSlice source candidate.Range)
            Assert.Equal<string list>(expectedExpressions, expressions)
            candidates

    /// Assert that one candidate expression is nested inside another candidate's source span.
    /// Returns the candidates for pipeline chaining.
    static member Assert_NestedCandidateExpressions
        (sourceSlice : string -> range -> string)
        (source : string)
        (expectedOuterExpression : string)
        (expectedInnerExpression : string)
        : Mutation list -> Mutation list =
        fun candidates ->
            let outerCandidate = candidates |> List.maxBy (fun candidate -> candidate.Range.EndColumn - candidate.Range.StartColumn)
            let innerCandidate = candidates |> List.minBy (fun candidate -> candidate.Range.EndColumn - candidate.Range.StartColumn)
            let outerExpression = sourceSlice source outerCandidate.Range
            let innerExpression = sourceSlice source innerCandidate.Range

            Assert.Contains(expectedOuterExpression, outerExpression)
            Assert.Contains(innerExpression, outerExpression)
            Assert.Equal(expectedInnerExpression, innerExpression.Trim())
            Assert.True(outerCandidate.Range.StartColumn <= innerCandidate.Range.StartColumn)
            Assert.True(outerCandidate.Range.EndColumn >= innerCandidate.Range.EndColumn)
            candidates

    /// Assert that relational candidates report their operators and retain full comparison mutation-site spans.
    /// Returns the candidates for pipeline chaining.
    static member Assert_RelationalCandidateSpans
        (sourceSlice : string -> range -> string)
        (source : string)
        (expectedOperators : (BuiltInMutation * string) list)
        : Mutation list -> Mutation list =
        fun candidates ->
            for kind, operatorText in expectedOperators do
                let candidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn kind)
                Assert.Equal(operatorText, sourceSlice source candidate.Range)

                match candidate.MutationSiteRange with
                | Some comparisonRange ->
                    let comparisonSource = sourceSlice source comparisonRange
                    Assert.True(comparisonSource.Length > operatorText.Length)
                    Assert.Contains(operatorText, comparisonSource)
                    Assert.Contains("left", comparisonSource)
                    Assert.Contains("right", comparisonSource)
                | None -> Assert.Fail($"Expected {kind} to retain its full comparison mutation-site span.")

            candidates

    /// Assert that arithmetic candidates report their operators and retain their full expression mutation-site spans.
    /// Returns the candidates for pipeline chaining.
    static member Assert_ArithmeticCandidateSpans
        (sourceSlice : string -> range -> string)
        (source : string)
        (expectedExpressions : (BuiltInMutation * string * string) list)
        : Mutation list -> Mutation list =
        fun candidates ->
            for kind, operatorText, expectedExpression in expectedExpressions do
                let candidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn kind)
                Assert.Equal(operatorText, sourceSlice source candidate.Range)

                match candidate.MutationSiteRange with
                | Some expressionRange ->
                    Assert.Contains(expectedExpression, sourceSlice source expressionRange)
                | None -> Assert.Fail($"Expected {kind} to retain its full expression mutation-site span.")

            candidates

    /// Assert that conditional candidates report their operators and retain their full expression mutation-site spans.
    /// Returns the candidates for pipeline chaining.
    static member Assert_ConditionalCandidateSpans
        (sourceSlice : string -> range -> string)
        (source : string)
        (expectedExpressions : (BuiltInMutation * string * string) list)
        : Mutation list -> Mutation list =
        fun candidates ->
            for kind, operatorText, expectedExpression in expectedExpressions do
                let candidate =
                    candidates
                    |> List.find (fun candidate ->
                        candidate.Kind = BuiltIn kind
                        && sourceSlice source candidate.Range = operatorText)

                match candidate.MutationSiteRange with
                | Some expressionRange ->
                    Assert.Contains(expectedExpression, sourceSlice source expressionRange)
                | None -> Assert.Fail($"Expected {kind} to retain its full expression mutation-site span.")

            candidates

    /// Escape a string for use in a JSON string value (handles backslashes and quotes).
    static member escapeJsonString (s : string) : string =
        s.Replace("\\", "\\\\").Replace("\"", "\\\"")

    /// Create a JSON config file with the specified fields and return its path.
    /// Returns the full path to the created config file.
    static member CreateConfigFile(baseDir : string, fileName : string, testProject : string, solutionRoot : string, file : string option, directory : string option, categories : (string * bool) list, ?customMutations : (string * bool * Sabota.MutationTypes.MutationDefinition) list, ?timeoutSeconds : int) : string =
        let escape = TestApp.escapeJsonString
        let categoriesJson =
            categories
            |> List.map (fun (name, enabled) ->
                let enabledStr = if enabled then "true" else "false"
                sprintf "        \"%s\": %s" name enabledStr
            )
            |> String.concat ",\n"
        let fileValue = Option.defaultValue "" file |> escape
        let dirValue = Option.defaultValue "" directory |> escape
        let timeoutJson =
            timeoutSeconds
            |> Option.defaultValue Stub.DefaultTestTimeoutSeconds
            |> sprintf "    \"timeout\": %d,\n"
        let customMutationsJson =
            match customMutations with
            | None -> ""
            | Some mutations ->
                let mutationEntries =
                    mutations
                    |> List.map (fun (description, enabled, definition) ->
                        let enabledValue = if enabled then "true" else "false"
                        sprintf "        {\"enabled\": %s, \"original\": \"%s\", \"replacement\": \"%s\", \"description\": \"%s\", \"survivorInterpretation\": \"%s\"}"
                            enabledValue
                            (escape definition.Original)
                            (escape definition.Replacement)
                            (escape description)
                            (escape definition.SurvivorInterpretation)
                    )
                    |> String.concat ",\n"
                ",\n    \"customMutations\": [\n" + mutationEntries + "\n    ]"
        let json =
            "{\n" +
            sprintf "    \"testProject\": \"%s\",\n" (escape testProject) +
            sprintf "    \"solutionRoot\": \"%s\",\n" (escape solutionRoot) +
            timeoutJson +
            sprintf "    \"file\": \"%s\",\n" fileValue +
            sprintf "    \"directory\": \"%s\",\n" dirValue +
            "    \"categories\":\n" +
            "    {\n" +
            categoriesJson + "\n" +
            "    }" +
            customMutationsJson + "\n" +
            "}"
        let path = Path.Combine(baseDir, fileName)
        File.WriteAllText(path, json)
        path



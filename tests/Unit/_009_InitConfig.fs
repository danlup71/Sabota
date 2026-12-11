module Tests._009_InitConfig

open System.IO
open System.Text.Json.Nodes
open Xunit
open Sabota.Args
open Sabota.Config
open Sabota.Files
open Sabota.MutationTypes
open TestApp

[<Fact>]
let ``01. when command line requests initialization, parsed options are returned`` () =
    // Arrange
    "init"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> ignore

[<Fact>]
let ``02. when initialization is followed by option flags, initialization is still selected`` () =
    // Arrange
    $"init -t {Stub.TestProjectName} -s {Stub.SolutionRootName}"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> ignore

[<Fact>]
let ``03. when initialization creates a config without discovered unions, all defaults are present`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        // Act
        []
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigCreated
        |> ignore
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        // Assert
        configPath
        |> loadConfig
        |> TestApp.Assert_Config_TestProject Stub.ConfigTestProjectPlaceholder
        |> TestApp.Assert_Config_SolutionRoot Stub.ConfigSolutionRootPlaceholder
        |> TestApp.Assert_Config_TimeoutSeconds Stub.DefaultTestTimeoutSeconds
        |> TestApp.Assert_Config_Categories_Equal Stub.AllMutationCategories
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``04. when init specifies files, only those files are marked for discovery`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, Stub.SolutionRootName, [Stub.File1FsName; Stub.File2FsName], [], baseDir)
    let files = String.concat "," env.Files
    let commandLine = $"init -f \"{files}\" -s \"{env.SolutionRoot}\"" |> TestApp.ParseCommandLine

    try
        // Act
        commandLine
        |> parseArgs
        // Assert
        |> TestApp.Assert_ParseResult_IsInit()
        |> TestApp.Assert_InitDiscoveryFiles_Equal env.Files
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``05. when init specifies directories, recursive source files are marked and generated files are excluded`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, Stub.SolutionRootName, [], [Stub.Dir1Name; Stub.Dir2Name], baseDir)
    let firstDirectory = env.Directories[0]
    let secondDirectory = env.Directories[1]
    let firstFiles =
        TestApp.CreateNestedFsFiles(
            firstDirectory,
            [ ("", Stub.File1FsName)
              (Stub.InitNestedDirectoryName, Stub.File2FsName)
              (Stub.InitExcludedBuildDirectoryName, Stub.TestFsName) ]
        )
    let secondFiles = TestApp.CreateNestedFsFiles(secondDirectory, [("", Stub.FileFsName)])
    let directories = String.concat "," env.Directories
    let commandLine = $"init -d \"{directories}\"" |> TestApp.ParseCommandLine
    let expectedFiles = [ firstFiles[0]; firstFiles[1]; secondFiles[0] ]

    try
        // Act
        commandLine
        |> parseArgs
        // Assert
        |> TestApp.Assert_ParseResult_IsInit()
        |> TestApp.Assert_InitDiscoveryFiles_Equal expectedFiles
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``06. when init specifies a solution root, recursive source files are marked for discovery`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, Stub.SolutionRootName, [], [], baseDir)
    let solutionFiles =
        TestApp.CreateNestedFsFiles(
            env.SolutionRoot,
            [ ("", Stub.File1FsName)
              (Stub.InitNestedDirectoryName, Stub.File2FsName)
              (Stub.InitExcludedBuildDirectoryName, Stub.TestFsName) ]
        )
    let commandLine = $"init -s \"{env.SolutionRoot}\"" |> TestApp.ParseCommandLine
    let expectedFiles = [ solutionFiles[0]; solutionFiles[1] ]

    try
        // Act
        commandLine
        |> parseArgs
        // Assert
        |> TestApp.Assert_ParseResult_IsInit()
        |> TestApp.Assert_InitDiscoveryFiles_Equal expectedFiles
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``07. when init has no discovery path, no files are marked for discovery`` () =
    // Arrange
    "init"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> TestApp.Assert_InitDiscoveryFiles_Equal []
    |> ignore

[<Fact>]
let ``08. when init specifies files and directories together, the target conflict is reported`` () =
    // Arrange
    $"init -f {Stub.FileFsName} -d {Stub.DirSrcName}"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsError_Contains "mutually exclusive"

[<Fact>]
let ``09. when init discovers a five-case union, only matching payloads are replaced`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitDiscoveredUnionSource)
        let parsedArgs =
            $"init -f \"{sourceFile}\""
            |> TestApp.ParseCommandLine
            |> parseArgs
            |> TestApp.Assert_ParseResult_IsInit()
        let files = discoverInitFiles parsedArgs

        // Act
        let discoveredUnionCases =
            files
            |> TestApp.Assert_DiscoveredUnionCases_Equal Stub.InitDiscoveredUnionCases
        discoveredUnionCases
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigCreated
        |> ignore

        // Assert
        Path.Combine(baseDir, Stub.ConfigFileName)
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal Stub.InitDiscoveredUnionMutations
        |> ignore

        let generatedConfigJson =
            Path.Combine(baseDir, Stub.ConfigFileName)
            |> File.ReadAllText
            |> JsonNode.Parse
            |> _.AsObject()
        let generatedMutation =
            generatedConfigJson["customMutations"].AsArray()
            |> Seq.find (fun mutation -> mutation["description"].GetValue<string>() = Stub.InitSuccessToAlternativeSuccessDescription)
            |> _.AsObject()
        Assert.False(generatedMutation.ContainsKey("unionTypeName"))
        Assert.False(generatedMutation.ContainsKey("payloadTypes"))
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``10. when init discovers union cases in an existing config, custom mutations are replaced and other settings are preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(configPath, Stub.InitExistingConfigJson)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitDiscoveredUnionSource)
        let discoveredUnionCases =
            [ sourceFile ]
            |> TestApp.Assert_DiscoveredUnionCases_Equal Stub.InitDiscoveredUnionCases
        let expectedMutations = Stub.InitDiscoveredUnionMutations

        // Act
        discoveredUnionCases
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigNotCreated
        |> ignore

        // Assert
        configPath
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal expectedMutations
        |> TestApp.Assert_ConfigFile_OtherProperties_Equal Stub.InitExistingConfigJson
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``11. when no union cases are available, existing custom mutations are cleared and other settings are preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(configPath, Stub.InitExistingConfigJson)

        // Act
        []
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigNotCreated
        |> ignore

        // Assert
        configPath
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal []
        |> TestApp.Assert_ConfigFile_OtherProperties_Equal Stub.InitExistingConfigJson
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``12. when init finds the same case label in different unions, generated mutations identify each union`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitDuplicateCaseUnionSource)
        let discoveredUnionCases =
            [ sourceFile ]
            |> TestApp.Assert_DiscoveredUnionCases_Equal Stub.InitDuplicateCaseUnionCases

        // Act
        discoveredUnionCases
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigCreated
        |> ignore

        // Assert
        Path.Combine(baseDir, Stub.ConfigFileName)
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal Stub.InitDuplicateCaseUnionMutations
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``13. when selected files contain no union cases, existing custom mutations are cleared`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(configPath, Stub.InitExistingConfigJson)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, "let answer = 42")
        let discoveredUnionCases =
            [ sourceFile ]
            |> TestApp.Assert_DiscoveredUnionCases_Equal []

        // Act
        discoveredUnionCases
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigNotCreated
        |> ignore

        // Assert
        configPath
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal []
        |> TestApp.Assert_ConfigFile_OtherProperties_Equal Stub.InitExistingConfigJson
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``14. when init finds same-named unions in different modules, generated mutations retain their scopes`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitScopedUnionSource)
        let discoveredUnionCases =
            [ sourceFile ]
            |> TestApp.Assert_DiscoveredUnionCases_Equal Stub.InitScopedUnionCases

        // Act
        discoveredUnionCases
        |> discoverCustomMutations
        |> createOrUpdateConfig
        |> TestApp.Assert_ConfigCreated
        |> ignore

        // Assert
        Path.Combine(baseDir, Stub.ConfigFileName)
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal Stub.InitScopedUnionMutations
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``15. when a union is declared in an explicitly named top-level module, discovery retains that scope`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitNamedModuleSource)

    try
        // Act
        [ sourceFile ]
        // Assert
        |> TestApp.Assert_DiscoveredUnionCases_Equal Stub.InitNamedModuleCases
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

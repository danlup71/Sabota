module Tests._009_InitConfig

open System.IO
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
let ``03. when config file does not exist, init creates it with all categories enabled`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        // Act
        let created = initConfig ()
        // Assert
        Assert.True(created, "initConfig should return true when file is created")
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        Assert.True(File.Exists configPath, $"Config file should exist at {configPath}")
        let config = loadConfig configPath
        config
        |> TestApp.Assert_Config_Categories_Count 9
        |> TestApp.Assert_Config_TimeoutSeconds Stub.DefaultTestTimeoutSeconds
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``04. when config file already exists, init does not overwrite it`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let existingPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(existingPath, "{ existing content }") |> ignore
        // Act
        let created = initConfig ()
        // Assert
        Assert.False(created, "initConfig should return false when file already exists")
        let content = File.ReadAllText(existingPath)
        Assert.Equal("{ existing content }", content)
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``05. when init creates config, testProject and solutionRoot are placeholder paths`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        // Act
        initConfig () |> ignore
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        let content = File.ReadAllText(configPath)
        // Assert
        Assert.Contains("Path_To_UnitTest.fsproj", content)
        Assert.Contains("Path_To_Solution_Folder", content)
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``06. when init creates config, all categories are set to true`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        // Act
        initConfig () |> ignore
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        let content = File.ReadAllText(configPath)
        // Assert
        let expectedCategories = ["Equality"; "RelationalBoundary"; "RelationalReversal"; "Boolean"; "Arithmetic"; "Conditional"; "Option"; "ReturnListValue"; "ControlFlow"]
        for cat in expectedCategories do
            Assert.Contains($"\"{cat}\": true", content)
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``07. when init specifies files, only those files are marked for discovery`` () =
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
let ``08. when init specifies directories, recursive source files are marked and generated files are excluded`` () =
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
let ``09. when init specifies a solution root, recursive source files are marked for discovery`` () =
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
let ``10. when init has no discovery path, no files are marked for discovery`` () =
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
let ``11. when init specifies files and directories together, the target conflict is reported`` () =
    // Arrange
    $"init -f {Stub.FileFsName} -d {Stub.DirSrcName}"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsError_Contains "mutually exclusive"

[<Fact>]
let ``12. when init discovers a five-case union, only matching payloads are replaced`` () =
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
        |> initConfigWithDiscoveredUnionCases true
        |> TestApp.Assert_ConfigCreated
        |> ignore

        // Assert
        Path.Combine(baseDir, Stub.ConfigFileName)
        |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal Stub.InitDiscoveredUnionMutations
        |> ignore
    finally
        Directory.SetCurrentDirectory(originalDir)
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``13. when init discovers union cases in an existing config, custom mutations are replaced and other settings are preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(configPath, Stub.InitExistingConfigJson)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitDiscoveredUnionSource)
        let shouldRewriteCustomMutations =
            $"init -f \"{sourceFile}\""
            |> TestApp.ParseCommandLine
            |> parseArgs
            |> TestApp.Assert_ParseResult_IsInit()
            |> hasInitParameters
        let discoveredUnionCases =
            [ sourceFile ]
            |> TestApp.Assert_DiscoveredUnionCases_Equal Stub.InitDiscoveredUnionCases
        let expectedMutations = Stub.InitDiscoveredUnionMutations

        // Act
        discoveredUnionCases
        |> initConfigWithDiscoveredUnionCases shouldRewriteCustomMutations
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
let ``14. when init has no parameters, existing custom mutations and settings are preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(configPath, Stub.InitExistingConfigJson)
        let shouldRewriteCustomMutations =
            "init"
            |> TestApp.ParseCommandLine
            |> parseArgs
            |> TestApp.Assert_ParseResult_IsInit()
            |> hasInitParameters
        let expectedMutations =
            [ (true, Stub.InitExistingCustomMutationOriginal, Stub.InitExistingCustomMutationReplacement, Stub.InitExistingCustomMutationDescription, Stub.InitExistingCustomMutationSurvivorInterpretation) ]

        // Act
        []
        |> initConfigWithDiscoveredUnionCases shouldRewriteCustomMutations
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
let ``15. when init finds the same case label in different unions, generated mutations identify each union`` () =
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
        |> initConfigWithDiscoveredUnionCases true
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
let ``16. when init has parameters but discovers no union cases, custom mutations are cleared`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let originalDir = Directory.GetCurrentDirectory()
    try
        Directory.SetCurrentDirectory(baseDir)
        let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
        File.WriteAllText(configPath, Stub.InitExistingConfigJson)
        let sourceFile = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, "let answer = 42")
        let shouldRewriteCustomMutations =
            $"init -f \"{sourceFile}\""
            |> TestApp.ParseCommandLine
            |> parseArgs
            |> TestApp.Assert_ParseResult_IsInit()
            |> hasInitParameters
        let discoveredUnionCases =
            [ sourceFile ]
            |> TestApp.Assert_DiscoveredUnionCases_Equal []

        // Act
        discoveredUnionCases
        |> initConfigWithDiscoveredUnionCases shouldRewriteCustomMutations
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
let ``17. when init finds same-named unions in different modules, generated mutations retain their scopes`` () =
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
        |> initConfigWithDiscoveredUnionCases true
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
let ``18. when a union is declared in an explicitly named top-level module, discovery retains that scope`` () =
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

module Tests._009_InitConfig

open System.Text.Json.Nodes
open Xunit
open Sabota.Application.Args
open Sabota.Application.Config
open Sabota.Infrastructure.Files
open Sabota.Types.MutationTypes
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
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO

    // Act
    []
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigCreated
    |> ignore

    // Assert
    let result = defaultConfigPath io |> loadConfig io
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
    Assert.Equal(defaultParallelization, config.Parallelization)
    Assert.Equal(defaultParallelCores, config.Cores)

    config
    |> TestApp.Assert_Config_TestProject Stub.ConfigTestProjectPlaceholder
    |> TestApp.Assert_Config_SolutionRoot Stub.ConfigSolutionRootPlaceholder
    |> TestApp.Assert_Config_TimeoutSeconds Stub.DefaultTestTimeoutSeconds
    |> TestApp.Assert_Config_Categories_Equal Stub.AllMutationCategories
    |> ignore

[<Fact>]
let ``04. when init specifies files, only those files are marked for discovery`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let currentDirectory = io.Directory.GetCurrentDirectory()
    let files =
        [ io.Path.Combine currentDirectory Stub.File1FsName
          io.Path.Combine currentDirectory Stub.File2FsName ]
    let filesArgument = String.concat "," files
    let commandLine = $"init -f \"{filesArgument}\"" |> TestApp.ParseCommandLine
    let expectedFiles = files |> List.map io.Path.GetFullPath

    // Act
    commandLine
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> TestApp.Assert_InitDiscoveryFiles_Equal io expectedFiles
    |> ignore

[<Fact>]
let ``05. when init specifies directories, recursive source files are marked and generated files are excluded`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let currentDirectory = io.Directory.GetCurrentDirectory()
    let firstDirectory = io.Path.Combine currentDirectory Stub.Dir1Name
    let secondDirectory = io.Path.Combine currentDirectory Stub.Dir2Name
    let firstFiles =
        TestApp.CreateNestedFsFiles(
            io,
            firstDirectory,
            [ ("", Stub.File1FsName)
              (Stub.InitNestedDirectoryName, Stub.File2FsName)
              (Stub.InitExcludedBuildDirectoryName, Stub.TestFsName) ]
        )
    let secondFiles = TestApp.CreateNestedFsFiles(io, secondDirectory, [("", Stub.FileFsName)])
    let directories = String.concat "," [ firstDirectory; secondDirectory ]
    let commandLine = $"init -d \"{directories}\"" |> TestApp.ParseCommandLine
    let expectedFiles = [ firstFiles[0]; firstFiles[1]; secondFiles[0] ]

    // Act
    commandLine
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> TestApp.Assert_InitDiscoveryFiles_Equal io expectedFiles
    |> ignore

[<Fact>]
let ``06. when init specifies a solution root, recursive source files are marked for discovery`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let solutionRoot = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.SolutionRootName
    let solutionFiles =
        TestApp.CreateNestedFsFiles(
            io,
            solutionRoot,
            [ ("", Stub.File1FsName)
              (Stub.InitNestedDirectoryName, Stub.File2FsName)
              (Stub.InitExcludedBuildDirectoryName, Stub.TestFsName) ]
        )
    let commandLine = $"init -s \"{solutionRoot}\"" |> TestApp.ParseCommandLine
    let expectedFiles = [ solutionFiles[0]; solutionFiles[1] ]

    // Act
    commandLine
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> TestApp.Assert_InitDiscoveryFiles_Equal io expectedFiles
    |> ignore

[<Fact>]
let ``07. when init has no discovery path, no files are marked for discovery`` () =
    // Arrange
    let ioMock = IoMock.Create()
    "init"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsInit()
    |> TestApp.Assert_InitDiscoveryFiles_Equal ioMock.InMemoryFileSystem.IO []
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
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let sourceFile = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.TestFsName
    io.File.WriteAllText sourceFile Stub.InitDiscoveredUnionSource
    let parsedArgs =
        $"init -f \"{sourceFile}\""
        |> TestApp.ParseCommandLine
        |> parseArgs
        |> TestApp.Assert_ParseResult_IsInit()
    let files = discoverInitFiles io parsedArgs

    // Act
    files
    |> TestApp.Assert_DiscoveredUnionCases_Equal io Stub.InitDiscoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigCreated
    |> ignore

    // Assert
    let configPath = defaultConfigPath io
    configPath
    |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal io Stub.InitDiscoveredUnionMutations
    |> ignore

    let generatedConfigJson =
        io.File.ReadAllText configPath
        |> JsonNode.Parse
        |> _.AsObject()
    let generatedMutation =
        generatedConfigJson["customMutations"].AsArray()
        |> Seq.find (fun mutation -> mutation["description"].GetValue<string>() = Stub.InitSuccessToAlternativeSuccessDescription)
        |> _.AsObject()
    Assert.False(generatedMutation.ContainsKey("unionTypeName"))
    Assert.False(generatedMutation.ContainsKey("payloadTypes"))

[<Fact>]
let ``10. when init discovers union cases in an existing config, custom mutations are replaced and other settings are preserved`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let configPath = defaultConfigPath io
    io.File.WriteAllText configPath Stub.InitExistingConfigJson
    let sourceFile = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.TestFsName
    io.File.WriteAllText sourceFile Stub.InitDiscoveredUnionSource
    let discoveredUnionCases =
        [ sourceFile ]
        |> TestApp.Assert_DiscoveredUnionCases_Equal io Stub.InitDiscoveredUnionCases
    let expectedMutations = Stub.InitDiscoveredUnionMutations

    // Act
    discoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigNotCreated
    |> ignore

    // Assert
    configPath
    |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal io expectedMutations
    |> TestApp.Assert_ConfigFile_OtherProperties_Equal io Stub.InitExistingConfigJson
    |> ignore

[<Fact>]
let ``11. when no union cases are available, existing custom mutations are cleared and other settings are preserved`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let configPath = defaultConfigPath io
    io.File.WriteAllText configPath Stub.InitExistingConfigJson

    // Act
    []
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigNotCreated
    |> ignore

    // Assert
    configPath
    |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal io []
    |> TestApp.Assert_ConfigFile_OtherProperties_Equal io Stub.InitExistingConfigJson
    |> ignore


[<Fact>]
let ``12. when init finds the same case label in different unions, generated mutations identify each union`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let sourceFile = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.TestFsName
    io.File.WriteAllText sourceFile Stub.InitDuplicateCaseUnionSource
    let discoveredUnionCases =
        [ sourceFile ]
        |> TestApp.Assert_DiscoveredUnionCases_Equal io Stub.InitDuplicateCaseUnionCases

    // Act
    discoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigCreated
    |> ignore

    // Assert
    defaultConfigPath io
    |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal io Stub.InitDuplicateCaseUnionMutations
    |> ignore

[<Fact>]
let ``13. when selected files contain no union cases, existing custom mutations are cleared`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let configPath = defaultConfigPath io
    io.File.WriteAllText configPath Stub.InitExistingConfigJson
    let sourceFile = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.TestFsName
    io.File.WriteAllText sourceFile "let answer = 42"
    let discoveredUnionCases =
        [ sourceFile ]
        |> TestApp.Assert_DiscoveredUnionCases_Equal io []

    // Act
    discoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigNotCreated
    |> ignore

    // Assert
    configPath
    |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal io []
    |> TestApp.Assert_ConfigFile_OtherProperties_Equal io Stub.InitExistingConfigJson
    |> ignore

[<Fact>]
let ``14. when init finds same-named unions in different modules, generated mutations retain their scopes`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let sourceFile = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.TestFsName
    io.File.WriteAllText sourceFile Stub.InitScopedUnionSource
    let discoveredUnionCases =
        [ sourceFile ]
        |> TestApp.Assert_DiscoveredUnionCases_Equal io Stub.InitScopedUnionCases

    // Act
    discoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> TestApp.Assert_ConfigCreated
    |> ignore

    // Assert
    defaultConfigPath io
    |> TestApp.Assert_ConfigFile_CustomMutationValues_Equal io Stub.InitScopedUnionMutations
    |> ignore

[<Fact>]
let ``15. when a union is declared in an explicitly named top-level module, discovery retains that scope`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let sourceFile = io.Path.Combine (io.Directory.GetCurrentDirectory()) Stub.TestFsName
    io.File.WriteAllText sourceFile Stub.InitNamedModuleSource

    // Act
    [ sourceFile ]
    // Assert
    |> TestApp.Assert_DiscoveredUnionCases_Equal io Stub.InitNamedModuleCases
    |> ignore

module Tests._007_ConfigLoading

open System.IO
open Xunit
open Sabota.Types.MutationTypes
open TestApp

[<Fact>]
let ``01. when config file does not exist, loading prints initialization guidance and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.NonExistentConfigFileName
    // Act
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "Config file not found"
    |> TestApp.Assert_ConfigLoad_Error_Contains "sabota init"
    |> ignore


[<Fact>]
let ``02. when config has relative test project path, it is resolved to absolute`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigSubDirName
    let resourcesDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ResourcesDirName
    let testProjectFile = ioMock.InMemoryFileSystem.IO.Path.Combine resourcesDir Stub.TestProjectName
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        configDir, Stub.ConfigFileName,
        "../" + Stub.ResourcesDirName + "/" + Stub.TestProjectName,
        "../" + Stub.ResourcesDirName,
        None, None,
        [("Equality", true)]
    )
    let expectedTestProject = ioMock.InMemoryFileSystem.IO.Path.GetFullPath testProjectFile

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    |> TestApp.Assert_ConfigResolve_Success

    // Assert
    |> TestApp.Assert_Config_TestProject expectedTestProject
    |> ignore


[<Fact>]
let ``03. when config has relative solution root path, it is resolved to absolute`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigSubDirName
    let resourcesDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ResourcesDirName
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        configDir, Stub.ConfigFileName,
        "../" + Stub.ResourcesDirName + "/" + Stub.TestProjectName,
        "../" + Stub.ResourcesDirName,
        None, None,
        [("Equality", true)]
    )
    let expectedSolutionRoot = ioMock.InMemoryFileSystem.IO.Path.GetFullPath resourcesDir

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    |> TestApp.Assert_ConfigResolve_Success

    // Assert
    |> TestApp.Assert_Config_SolutionRoot expectedSolutionRoot
    |> ignore


[<Fact>]
let ``04. when config has parent directory traversal paths, they are normalized`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigSubDirName
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        configDir, Stub.ConfigFileName,
        "../../" + Stub.ResourcesDirName + "/" + Stub.UnitTestDirName + "/" + Stub.TestProjectName,
        "../../" + Stub.ResourcesDirName,
        None, None,
        [("Equality", true)]
    )

    // Act
    let config =
        Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
        |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
        |> TestApp.Assert_ConfigResolve_Success

    // Assert - paths should not contain '..'
    config.TestProject
    |> TestApp.Assert_Path_NoDotDot
    |> TestApp.Assert_Path_IsAbsolute
    |> ignore

    config.SolutionRoot
    |> TestApp.Assert_Path_NoDotDot
    |> TestApp.Assert_Path_IsAbsolute
    |> ignore


[<Fact>]
let ``05. when config has absolute paths, they are preserved and normalized`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let resourcesDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ResourcesDirName
    let testProjectFile = ioMock.InMemoryFileSystem.IO.Path.Combine resourcesDir Stub.TestProjectName
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        baseDir, Stub.ConfigFileName,
        testProjectFile,
        resourcesDir,
        None, None,
        [("Equality", true)]
    )

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    |> TestApp.Assert_ConfigResolve_Success

    // Assert
    |> TestApp.Assert_Config_TestProject testProjectFile
    |> TestApp.Assert_Config_SolutionRoot resourcesDir
    |> ignore


[<Fact>]
let ``06. when config has empty file and directory fields, they are None`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
        Stub.TestProjectName,
        Stub.SolutionRootName,
        None, None,
        [("Equality", true)]
    )

    // Act
    let config = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath

    // Assert
    config
    |> TestApp.Assert_Config_File None
    |> TestApp.Assert_Config_Directory None
    |> ignore


[<Fact>]
let ``07. when config has enabled categories, they are loaded`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
        Stub.TestProjectName,
        Stub.SolutionRootName,
        None, None,
        [("Equality", true); ("Boolean", true); ("Arithmetic", false)]
    )

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath

    // Assert
    |> TestApp.Assert_Config_Categories_Contains MutationCategory.Equality
    |> TestApp.Assert_Config_Categories_Contains MutationCategory.Boolean
    |> (fun c ->
        Assert.False(List.contains MutationCategory.Arithmetic c.Categories, "Arithmetic should not be in categories")
        c)
    |> ignore


[<Fact>]
let ``08. when config has all categories enabled, all are loaded`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
        Stub.TestProjectName,
        Stub.SolutionRootName,
        None, None,
        [("Equality", true); ("RelationalBoundary", true); ("RelationalReversal", true);
         ("Boolean", true); ("Arithmetic", true); ("Conditional", true);
         ("Option", true); ("ReturnListValue", true); ("ControlFlow", true)]
    )

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath

    // Assert
    |> TestApp.Assert_Config_Categories_Count 9
    |> ignore


[<Fact>]
let ``09. when config contains a relative path, it is resolved against config directory`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigFileName
    let relativePath = "../" + Stub.ResourcesDirName + "/" + Stub.TestProjectName
    let expectedPath =
        ioMock.InMemoryFileSystem.IO.Path.Combine baseDir relativePath
        |> ioMock.InMemoryFileSystem.IO.Path.GetFullPath

    // Act
    Sabota.Application.Args.resolvePathsRelativeToConfig ioMock.InMemoryFileSystem.IO configPath relativePath

    // Assert
    |> TestApp.Assert_Path_IsAbsolute
    |> TestApp.Assert_Path_NoDotDot
    |> TestApp.Assert_Path_Equal expectedPath
    |> ignore


[<Fact>]
let ``10. when config contains an absolute path, it is normalized`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigFileName
    let absolutePath = Path.Combine(baseDir, "..", Stub.ResourcesDirName, ".", Stub.TestProjectName)
    let expectedPath = ioMock.InMemoryFileSystem.IO.Path.GetFullPath absolutePath

    // Act
    Sabota.Application.Args.resolvePathsRelativeToConfig ioMock.InMemoryFileSystem.IO configPath absolutePath

    // Assert
    |> TestApp.Assert_Path_IsAbsolute
    |> TestApp.Assert_Path_NoDotDot
    |> TestApp.Assert_Path_Equal expectedPath
    |> ignore


[<Fact>]
let ``11. when config file has relative file field, it is resolved to absolute`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigSubDirName
    let sourceDirectory = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.DirSrcName
    let sourceFile = ioMock.InMemoryFileSystem.IO.Path.Combine sourceDirectory Stub.FileFsName
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        configDir, Stub.ConfigFileName,
        "../" + Stub.TestProjectName,
        "..",
        Some("../" + Stub.DirSrcName + "/" + Stub.FileFsName),
        None,
        [("Equality", true)]
    )
    let expectedFile = ioMock.InMemoryFileSystem.IO.Path.GetFullPath sourceFile

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    |> TestApp.Assert_ConfigResolve_Success

    // Assert
    |> TestApp.Assert_Config_File (Some expectedFile)
    |> ignore


[<Fact>]
let ``12. when config file has relative directory field, it is resolved to absolute`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let baseDir = Stub.ConfigTestBaseDirectory
    let configDir = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.ConfigSubDirName
    let sourceDirectory = ioMock.InMemoryFileSystem.IO.Path.Combine baseDir Stub.DirSrcName
    let configPath = TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        configDir, Stub.ConfigFileName,
        "../" + Stub.TestProjectName,
        "..",
        None,
        Some("../" + Stub.DirSrcName),
        [("Equality", true)]
    )
    let expectedDir = ioMock.InMemoryFileSystem.IO.Path.GetFullPath sourceDirectory

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    |> TestApp.Assert_ConfigResolve_Success

    // Assert
    |> TestApp.Assert_Config_Directory (Some expectedDir)
    |> ignore


[<Fact>]
let ``13. when config includes custom mutations, only enabled definitions are mapped`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath =
        TestApp.CreateConfigFile(
            ioMock.InMemoryFileSystem.IO,
            Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)],
            customMutations =
                [ (Stub.ConfiguredCustomMutationDescription, true, Stub.ConfiguredCustomMutationDefinition)
                  (Stub.DisabledCustomMutationDescription, false, Stub.ConfiguredCustomMutationDefinition) ]
        )

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath

    // Assert
    |> TestApp.Assert_Config_CustomMutations_Equals Stub.ConfiguredCustomMutationDefinitions
    |> ignore


[<Fact>]
let ``14. when config specifies a test timeout, the configured seconds are loaded`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath =
        TestApp.CreateConfigFile(
            ioMock.InMemoryFileSystem.IO,
            Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)],
            timeoutSeconds = Stub.ConfiguredTestTimeoutSeconds
        )

    // Act
    Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    // Assert
    |> TestApp.Assert_Config_TimeoutSeconds Stub.ConfiguredTestTimeoutSeconds
    |> ignore


[<Theory>]
[<InlineData(0)>]
[<InlineData(-1)>]
let ``15. when config has a non-positive test timeout, loading prints an error and fails`` (timeoutSeconds : int) =
    // Arrange
    let ioMock = IoMock.Create()
    TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
        Stub.TestProjectName,
        Stub.SolutionRootName,
        None,
        None,
        [(Stub.ConfiguredCategoryName, true)],
        timeoutSeconds = timeoutSeconds
    )

    // Act
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "timeout"
    |> TestApp.Assert_ConfigLoad_Error_Contains "positive"
    |> ignore


[<Fact>]
let ``16. when config has an empty test project, loading prints an error and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
        "",
        Stub.SolutionRootName,
        None,
        None,
        [(Stub.ConfiguredCategoryName, true)]
    )

    // Act
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "testProject"
    |> ignore


[<Fact>]
let ``17. when config has an empty solution root, loading prints an error and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    TestApp.CreateConfigFile(
        ioMock.InMemoryFileSystem.IO,
        Stub.ConfigTestBaseDirectory, Stub.ConfigFileName,
        Stub.TestProjectName,
        "",
        None,
        None,
        [(Stub.ConfiguredCategoryName, true)]
    )

    // Act
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "solutionRoot"
    |> ignore


[<Fact>]
let ``18. when config omits the timeout, loading prints an error and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath Stub.ConfigDtoMissingTimeoutJson

    // Act
    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "timeout"
    |> TestApp.Assert_ConfigLoad_Error_Contains "positive"
    |> ignore


[<Fact>]
let ``19. when config timeout is not an integer, loading reports malformed config and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath Stub.ConfigDtoInvalidTimeoutJson

    // Act
    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
    |> ignore


[<Fact>]
let ``20. when a custom mutation field has the wrong type, loading prints an error and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath Stub.ConfigDtoMalformedMutationsJson

    // Act
    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
    |> ignore


[<Fact>]
let ``21. when a category value is not a boolean, loading prints an error and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath Stub.ConfigDtoInvalidCategoriesJson

    // Act
    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
    |> ignore


[<Fact>]
let ``22. when config JSON is malformed, loading prints the source line and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath Stub.ConfigMalformedJson

    // Act
    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
    |> TestApp.Assert_ConfigLoad_Error_Contains "line 3"
    |> ignore


[<Fact>]
let ``23. when the test project is missing, validation reports a missing requirement`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    { ConfigDefaults.Default with SolutionRoot = Stub.SolutionRootName }

    // Act
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    // Assert
    |> TestApp.Assert_RequiredSettings_MissingTestProject
    |> ignore


[<Fact>]
let ``24. when the solution root is missing, validation reports a missing requirement`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    { ConfigDefaults.Default with TestProject = Stub.TestProjectName }

    // Act
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    // Assert
    |> TestApp.Assert_RequiredSettings_MissingSolutionRoot
    |> ignore


[<Fact>]
let ``25. when a configured path contains an invalid value, validation reports it`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    { ConfigDefaults.Default with
        TestProject = Stub.InvalidPathName
        SolutionRoot = Stub.SolutionRootName }

    // Act
    |> Sabota.Application.Args.validateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    // Assert
    |> TestApp.Assert_ConfigResolve_Error_Contains "Invalid path in config or command line"
    |> ignore


[<Fact>]
let ``26. when a custom mutation field is null or blank, config loading fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    let requiredFields = [ "original"; "replacement"; "description"; "survivorInterpretation" ]
    let invalidValues = [ null; ""; "   " ]

    // Act and assert
    for field in requiredFields do
        for value in invalidValues do
            let jsonValue =
                if isNull value then "null"
                else System.Text.Json.JsonSerializer.Serialize(value)

            let fieldValue name defaultValue =
                if field = name then jsonValue else defaultValue

            let customMutationJson =
                sprintf """{"enabled":false,"original":%s,"replacement":%s,"description":%s,"survivorInterpretation":%s}"""
                    (fieldValue "original" "\"Yes\"")
                    (fieldValue "replacement" "\"No\"")
                    (fieldValue "description" "\"Replace Yes with No\"")
                    (fieldValue "survivorInterpretation" "\"The tests did not detect the replacement.\"")

            let configJson =
                sprintf """{"testProject":"test.fsproj","solutionRoot":".","timeout":60,"categories":{"Equality":true},"customMutations":[%s]}"""
                    customMutationJson

            ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath configJson

            configPath
            |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
            |> TestApp.Assert_ConfigLoad_Error_Contains $"customMutations[0].{field}"
            |> TestApp.Assert_ConfigLoad_Error_Contains "required"
            |> ignore

    ioMock.InMemoryFileSystem.IO.File.WriteAllText
        configPath
        """{"testProject":"test.fsproj","solutionRoot":".","timeout":60,"categories":{"Equality":true},"customMutations":[null]}"""

    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    |> TestApp.Assert_ConfigLoad_Error_Contains "customMutations[0]"
    |> TestApp.Assert_ConfigLoad_Error_Contains "required"
    |> ignore


[<Fact>]
let ``27. when config omits categories, loading prints an error and fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let configPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    ioMock.InMemoryFileSystem.IO.File.WriteAllText configPath Stub.ConfigDtoMissingCategoriesJson

    // Act
    configPath
    |> TestApp.Assert_ConfigLoad_Fails ioMock.InMemoryFileSystem.IO
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "categories"
    |> ignore


[<Fact>]
let ``28. when config omits parallel settings, their defaults are applied`` () =
    let io = (IoMock.Create()).InMemoryFileSystem.IO
    let configPath = io.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    io.File.WriteAllText configPath Stub.ConfigDtoMissingParallelizationJson

    let config = Sabota.Application.Config.loadConfig io configPath

    Assert.Equal(defaultParallelization, config.Parallelization)
    Assert.Equal(defaultParallelCores, config.Cores)


[<Fact>]
let ``29. configured parallelization and cores are loaded`` () =
    let io = (IoMock.Create()).InMemoryFileSystem.IO
    let configPath =
        TestApp.CreateConfigFile(
            io,
            Stub.ConfigTestBaseDirectory,
            Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [ "Equality", true ],
            parallelization = false,
            cores = 3)

    let config = Sabota.Application.Config.loadConfig io configPath

    Assert.False(config.Parallelization)
    Assert.Equal(3, config.Cores)


[<Fact>]
let ``30. config rejects a non-positive core count`` () =
    let io = (IoMock.Create()).InMemoryFileSystem.IO
    let configPath =
        TestApp.CreateConfigFile(
            io,
            Stub.ConfigTestBaseDirectory,
            Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [ "Equality", true ],
            cores = 0)

    configPath
    |> TestApp.Assert_ConfigLoad_Fails io
    |> TestApp.Assert_ConfigLoad_Error_Contains "Invalid config value for 'cores': expected a positive integer."
    |> ignore

module Tests._007_ConfigLoading

open System
open System.IO
open Xunit
open Sabota.MutationTypes
open TestApp

let private noCliOverrides : Sabota.ArgsTypes.ParsedArgs =
    { TestProject = None
      SolutionRoot = None
      Target = None
      Categories = None
      ConfigPath = None }


[<Fact>]
let ``01. when config file does not exist, loading prints initialization guidance and fails`` () =
    // Arrange
    let nonExistentPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), Stub.NonExistentConfigFileName)

    // Act
    nonExistentPath
    |> TestApp.Assert_ConfigLoad_Fails
    // Assert
    |> TestApp.Assert_ConfigLoad_Error_Contains "Config file not found"
    |> TestApp.Assert_ConfigLoad_Error_Contains "sabota init"
    |> ignore


[<Fact>]
let ``02. when config has relative test project path, it is resolved to absolute`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configDir = Path.Combine(baseDir, Stub.ConfigSubDirName)
    Directory.CreateDirectory(configDir) |> ignore
    let resourcesDir = Path.Combine(baseDir, Stub.ResourcesDirName)
    Directory.CreateDirectory(resourcesDir) |> ignore
    let testProjectFile = Path.Combine(resourcesDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            configDir, Stub.ConfigFileName,
            "../" + Stub.ResourcesDirName + "/" + Stub.TestProjectName,
            "../" + Stub.ResourcesDirName,
            None, None,
            [("Equality", true)]
        )
        let expectedTestProject = Path.GetFullPath(testProjectFile)

        // Act
        let config =
            Sabota.Config.loadConfig configPath
            |> Sabota.Args.validateSettings configPath noCliOverrides
            |> TestApp.Assert_ConfigResolve_Success

        // Assert
        config
        |> TestApp.Assert_Config_TestProject expectedTestProject
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``03. when config has relative solution root path, it is resolved to absolute`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configDir = Path.Combine(baseDir, Stub.ConfigSubDirName)
    Directory.CreateDirectory(configDir) |> ignore
    let resourcesDir = Path.Combine(baseDir, Stub.ResourcesDirName)
    Directory.CreateDirectory(resourcesDir) |> ignore
    let testProjectFile = Path.Combine(resourcesDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            configDir, Stub.ConfigFileName,
            "../" + Stub.ResourcesDirName + "/" + Stub.TestProjectName,
            "../" + Stub.ResourcesDirName,
            None, None,
            [("Equality", true)]
        )
        let expectedSolutionRoot = Path.GetFullPath(resourcesDir)

        // Act
        let config =
            Sabota.Config.loadConfig configPath
            |> Sabota.Args.validateSettings configPath noCliOverrides
            |> TestApp.Assert_ConfigResolve_Success

        // Assert
        config
        |> TestApp.Assert_Config_SolutionRoot expectedSolutionRoot
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``04. when config has parent directory traversal paths, they are normalized`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configDir = Path.Combine(baseDir, Stub.ConfigSubDirName)
    Directory.CreateDirectory(configDir) |> ignore
    let resourcesDir = Path.Combine(baseDir, Stub.ResourcesDirName)
    Directory.CreateDirectory(resourcesDir) |> ignore
    let unitTestDir = Path.Combine(resourcesDir, Stub.UnitTestDirName)
    Directory.CreateDirectory(unitTestDir) |> ignore
    let testProjectFile = Path.Combine(unitTestDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            configDir, Stub.ConfigFileName,
            "../../" + Stub.ResourcesDirName + "/" + Stub.UnitTestDirName + "/" + Stub.TestProjectName,
            "../../" + Stub.ResourcesDirName,
            None, None,
            [("Equality", true)]
        )

        // Act
        let config =
            Sabota.Config.loadConfig configPath
            |> Sabota.Args.validateSettings configPath noCliOverrides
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
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``05. when config has absolute paths, they are preserved and normalized`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let resourcesDir = Path.Combine(baseDir, Stub.ResourcesDirName)
    Directory.CreateDirectory(resourcesDir) |> ignore
    let testProjectFile = Path.Combine(resourcesDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            testProjectFile,
            resourcesDir,
            None, None,
            [("Equality", true)]
        )

        // Act
        let config =
            Sabota.Config.loadConfig configPath
            |> Sabota.Args.validateSettings configPath noCliOverrides
            |> TestApp.Assert_ConfigResolve_Success

        // Assert
        config
        |> TestApp.Assert_Config_TestProject testProjectFile
        |> TestApp.Assert_Config_SolutionRoot resourcesDir
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``06. when config has empty file and directory fields, they are None`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let resourcesDir = Path.Combine(baseDir, Stub.ResourcesDirName)
    Directory.CreateDirectory(resourcesDir) |> ignore
    let testProjectFile = Path.Combine(resourcesDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None, None,
            [("Equality", true)]
        )

        // Act
        let config =
            Sabota.Config.loadConfig configPath

        // Assert
        config
        |> TestApp.Assert_Config_File None
        |> TestApp.Assert_Config_Directory None
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``07. when config has enabled categories, they are loaded`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let testProjectFile = Path.Combine(baseDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None, None,
            [("Equality", true); ("Boolean", true); ("Arithmetic", false)]
        )

        // Act
        let config =
            Sabota.Config.loadConfig configPath

        // Assert
        config
        |> TestApp.Assert_Config_Categories_Contains MutationCategory.Equality
        |> TestApp.Assert_Config_Categories_Contains MutationCategory.Boolean
        |> (fun c ->
            Assert.False(List.contains MutationCategory.Arithmetic c.Categories, "Arithmetic should not be in categories")
            c)
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``08. when config has all categories enabled, all are loaded`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let testProjectFile = Path.Combine(baseDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None, None,
            [("Equality", true); ("RelationalBoundary", true); ("RelationalReversal", true);
             ("Boolean", true); ("Arithmetic", true); ("Conditional", true);
             ("Option", true); ("ReturnListValue", true); ("ControlFlow", true)]
        )

        // Act
        let config =
            Sabota.Config.loadConfig configPath

        // Assert
        config
        |> TestApp.Assert_Config_Categories_Count 9
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``09. when config contains a relative path, it is resolved against config directory`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, "{}") |> ignore
    let relativePath = "../" + Stub.ResourcesDirName + "/" + Stub.TestProjectName
    let expectedPath = Path.GetFullPath(Path.Combine(baseDir, relativePath))
    try
        // Act
        let resolvedPath = Sabota.KernelFunctions.resolvePathRelativeToConfig configPath relativePath

        // Assert
        resolvedPath
        |> TestApp.Assert_Path_IsAbsolute
        |> TestApp.Assert_Path_NoDotDot
        |> TestApp.Assert_Path_Equal expectedPath
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``10. when config contains an absolute path, it is normalized`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, "{}") |> ignore
    let absolutePath = Path.Combine(baseDir, "..", Stub.ResourcesDirName, ".", Stub.TestProjectName)
    let expectedPath = Path.GetFullPath(absolutePath)
    try
        // Act
        let resolvedPath = Sabota.KernelFunctions.resolvePathRelativeToConfig configPath absolutePath

        // Assert
        resolvedPath
        |> TestApp.Assert_Path_IsAbsolute
        |> TestApp.Assert_Path_NoDotDot
        |> TestApp.Assert_Path_Equal expectedPath
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``11. when config file has relative file field, it is resolved to absolute`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configDir = Path.Combine(baseDir, Stub.ConfigSubDirName)
    Directory.CreateDirectory(configDir) |> ignore
    let srcDir = Path.Combine(baseDir, Stub.DirSrcName)
    Directory.CreateDirectory(srcDir) |> ignore
    let fileFs = Path.Combine(srcDir, Stub.FileFsName)
    File.WriteAllText(fileFs, "let x = 1") |> ignore
    let testProjectFile = Path.Combine(baseDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            configDir, Stub.ConfigFileName,
            "../" + Stub.TestProjectName,
            "..",
            Some("../" + Stub.DirSrcName + "/" + Stub.FileFsName),
            None,
            [("Equality", true)]
        )
        let expectedFile = Path.GetFullPath(fileFs)

        // Act
        let config =
            Sabota.Config.loadConfig configPath
            |> Sabota.Args.validateSettings configPath noCliOverrides
            |> TestApp.Assert_ConfigResolve_Success

        // Assert
        config
        |> TestApp.Assert_Config_File (Some expectedFile)
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``12. when config file has relative directory field, it is resolved to absolute`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configDir = Path.Combine(baseDir, Stub.ConfigSubDirName)
    Directory.CreateDirectory(configDir) |> ignore
    let srcDir = Path.Combine(baseDir, Stub.DirSrcName)
    Directory.CreateDirectory(srcDir) |> ignore
    let testProjectFile = Path.Combine(baseDir, Stub.TestProjectName)
    File.WriteAllText(testProjectFile, "<Project/>") |> ignore
    try
        let configPath = TestApp.CreateConfigFile(
            configDir, Stub.ConfigFileName,
            "../" + Stub.TestProjectName,
            "..",
            None,
            Some("../" + Stub.DirSrcName),
            [("Equality", true)]
        )
        let expectedDir = Path.GetFullPath(srcDir)

        // Act
        let config =
            Sabota.Config.loadConfig configPath
            |> Sabota.Args.validateSettings configPath noCliOverrides
            |> TestApp.Assert_ConfigResolve_Success

        // Assert
        config
        |> TestApp.Assert_Config_Directory (Some expectedDir)
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``13. when config includes custom mutations, only enabled definitions are mapped`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath =
        TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)],
            customMutations =
                [ (Stub.ConfiguredCustomMutationDescription, true, Stub.ConfiguredCustomMutationDefinition)
                  (Stub.DisabledCustomMutationDescription, false, Stub.ConfiguredCustomMutationDefinition) ]
        )

    try
        // Act
        let config =
            Sabota.Config.loadConfig configPath

        // Assert
        config
        |> TestApp.Assert_Config_CustomMutations_Equals Stub.ConfiguredCustomMutationDefinitions
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``14. when config specifies a test timeout, the configured seconds are loaded`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath =
        TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)],
            timeoutSeconds = Stub.ConfiguredTestTimeoutSeconds
        )

    try
        // Act
        Sabota.Config.loadConfig configPath
        // Assert
        |> TestApp.Assert_Config_TimeoutSeconds Stub.ConfiguredTestTimeoutSeconds
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Theory>]
[<InlineData(0)>]
[<InlineData(-1)>]
let ``15. when config has a non-positive test timeout, loading prints an error and fails`` (timeoutSeconds : int) =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath =
        TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            Stub.SolutionRootName,
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)],
            timeoutSeconds = timeoutSeconds
        )

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "timeout"
        |> TestApp.Assert_ConfigLoad_Error_Contains "positive"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``16. when config has an empty test project, loading prints an error and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath =
        TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            "",
            Stub.SolutionRootName,
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)]
        )

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "testProject"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``17. when config has an empty solution root, loading prints an error and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath =
        TestApp.CreateConfigFile(
            baseDir, Stub.ConfigFileName,
            Stub.TestProjectName,
            "",
            None,
            None,
            [(Stub.ConfiguredCategoryName, true)]
        )

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "solutionRoot"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``18. when config omits the timeout, loading prints an error and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, Stub.ConfigDtoMissingTimeoutJson)

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "timeout"
        |> TestApp.Assert_ConfigLoad_Error_Contains "positive"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``19. when config timeout is not an integer, loading reports malformed config and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, Stub.ConfigDtoInvalidTimeoutJson)

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``20. when a custom mutation field has the wrong type, loading prints an error and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, Stub.ConfigDtoMalformedMutationsJson)

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``21. when a category value is not a boolean, loading prints an error and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, Stub.ConfigDtoInvalidCategoriesJson)

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``22. when config JSON is malformed, loading prints the source line and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, Stub.ConfigMalformedJson)

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "Malformed config file"
        |> TestApp.Assert_ConfigLoad_Error_Contains "line 3"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``23. when the test project is missing, validation reports a missing requirement`` () =
    // Arrange
    let configPath = Path.Combine(Path.GetTempPath(), Stub.ConfigFileName)
    let config = { ConfigDefaults.Default with SolutionRoot = Stub.SolutionRootName }

    // Act
    config
    |> Sabota.Args.validateSettings configPath noCliOverrides
    // Assert
    |> TestApp.Assert_RequiredSettings_MissingTestProject
    |> ignore


[<Fact>]
let ``24. when the solution root is missing, validation reports a missing requirement`` () =
    // Arrange
    let configPath = Path.Combine(Path.GetTempPath(), Stub.ConfigFileName)
    let config = { ConfigDefaults.Default with TestProject = Stub.TestProjectName }

    // Act
    config
    |> Sabota.Args.validateSettings configPath noCliOverrides
    // Assert
    |> TestApp.Assert_RequiredSettings_MissingSolutionRoot
    |> ignore


[<Fact>]
let ``25. when a configured path contains an invalid value, validation reports it`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    let config =
        { ConfigDefaults.Default with
            TestProject = Stub.InvalidPathName
            SolutionRoot = Stub.SolutionRootName }

    try
        // Act
        config
        |> Sabota.Args.validateSettings configPath noCliOverrides
        // Assert
        |> TestApp.Assert_ConfigResolve_Error_Contains "Invalid path in config or command line"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``26. when a custom mutation field is null or blank, config loading fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    let requiredFields = [ "original"; "replacement"; "description"; "survivorInterpretation" ]
    let invalidValues = [ null; ""; "   " ]

    try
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

                File.WriteAllText(configPath, configJson)

                configPath
                |> TestApp.Assert_ConfigLoad_Fails
                |> TestApp.Assert_ConfigLoad_Error_Contains $"customMutations[0].{field}"
                |> TestApp.Assert_ConfigLoad_Error_Contains "required"
                |> ignore

        File.WriteAllText(
            configPath,
            """{"testProject":"test.fsproj","solutionRoot":".","timeout":60,"categories":{"Equality":true},"customMutations":[null]}"""
        )

        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        |> TestApp.Assert_ConfigLoad_Error_Contains "customMutations[0]"
        |> TestApp.Assert_ConfigLoad_Error_Contains "required"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``27. when config omits categories, loading prints an error and fails`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let configPath = Path.Combine(baseDir, Stub.ConfigFileName)
    File.WriteAllText(configPath, Stub.ConfigDtoMissingCategoriesJson)

    try
        // Act
        configPath
        |> TestApp.Assert_ConfigLoad_Fails
        // Assert
        |> TestApp.Assert_ConfigLoad_Error_Contains "categories"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

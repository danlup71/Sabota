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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
        config
    
        |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
        config
        |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
        
        let parsed = 
            config
            |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
            |> TestApp.Assert_ConfigResolve_Success 
    
        // Assert - paths should not contain '..'
        parsed.TestProject
        |> TestApp.Assert_Path_NoDotDot
        |> TestApp.Assert_Path_IsAbsolute
        |> ignore

        parsed.SolutionRoot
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
        config
        |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
    // Assert
        config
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
    // Assert
        config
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
    Sabota.Application.Args.resolvePaths ioMock.InMemoryFileSystem.IO configPath relativePath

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
    Sabota.Application.Args.resolvePaths ioMock.InMemoryFileSystem.IO configPath absolutePath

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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
        config
        |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
        config
        |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
    // Assert
        config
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
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO configPath
    match result with
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    
    | Ok config ->
    // Assert
        config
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
    |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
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
    |> Sabota.Application.Args.tryValidateSettings ioMock.InMemoryFileSystem.IO configPath Stub.noCliOverrides
    // Assert
    |> TestApp.Assert_ConfigResolve_Error_Contains "Invalid path in config or command line"
    |> ignore


[<Fact>]
let ``26. when an enabled custom mutation field or entry is invalid, config loading fails`` () =
    // Arrange
    let io = IoMock.Create().InMemoryFileSystem.IO
    let configPath = io.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    let fields = [ "original"; "replacement"; "description"; "survivorInterpretation" ]
    let invalidValues = [ null; ""; "   " ]

    // Act and assert: enabled mutations require every field.
    for field in fields do
        for value in invalidValues do
            io.File.WriteAllText configPath (Stub.customMutationConfigJson true field value)
            configPath
            |> TestApp.Assert_ConfigLoad_Fails io
            |> TestApp.Assert_ConfigLoad_Error_Contains $"customMutations[0].{field}"
            |> TestApp.Assert_ConfigLoad_Error_Contains "required"
            |> ignore

    io.File.WriteAllText
        configPath
        """{"testProject":"test.fsproj","solutionRoot":".","timeout":60,"categories":{"Equality":true},"customMutations":[null]}"""

    configPath
    |> TestApp.Assert_ConfigLoad_Fails io
    |> TestApp.Assert_ConfigLoad_Error_Contains "customMutations[0]"
    |> TestApp.Assert_ConfigLoad_Error_Contains "required"
    |> ignore


[<Fact>]
let ``27. when a custom mutation is disabled, only its description is required`` () =
    // Arrange
    let io = IoMock.Create().InMemoryFileSystem.IO
    let configPath = io.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    let invalidValues = [ null; ""; "   " ]

    // Act and assert: a disabled mutation still requires a description.
    for value in invalidValues do
        io.File.WriteAllText configPath (Stub.customMutationConfigJson false "description" value)
        configPath
        |> TestApp.Assert_ConfigLoad_Fails io
        |> TestApp.Assert_ConfigLoad_Error_Contains "customMutations[0].description"
        |> TestApp.Assert_ConfigLoad_Error_Contains "required"
        |> ignore

    // Definition fields are ignored while the mutation is disabled.
    for field in [ "original"; "replacement"; "survivorInterpretation" ] do
        for value in invalidValues do
            io.File.WriteAllText configPath (Stub.customMutationConfigJson false field value)
            match Sabota.Application.Config.loadConfig io configPath with
            | Ok _ -> ()
            | Error err -> Assert.Fail($"Expected disabled mutation field '{field}' to be ignored, but got Error: {err}")


[<Fact>]
let ``28. when config omits categories, loading prints an error and fails`` () =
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
let ``29. when config omits parallel settings, their defaults are applied`` () =
    let io = IoMock.Create().InMemoryFileSystem.IO
    let configPath = io.Path.Combine Stub.ConfigTestBaseDirectory Stub.ConfigFileName
    io.File.WriteAllText configPath Stub.ConfigDtoMissingParallelizationJson

    let result = Sabota.Application.Config.loadConfig io configPath
    match result with
    | Ok config ->
        Assert.Equal(defaultParallelization, config.Parallelization)
        Assert.Equal(defaultParallelCores, config.Cores)
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    



[<Fact>]
let ``30. configured parallelization and cores are loaded`` () =
    let io = IoMock.Create().InMemoryFileSystem.IO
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

    let result = Sabota.Application.Config.loadConfig io configPath
    match result with
    | Ok config ->
        Assert.False(config.Parallelization)
        Assert.Equal(3, config.Cores)
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    



[<Fact>]
let ``31. config rejects a non-positive core count`` () =
    let io = IoMock.Create().InMemoryFileSystem.IO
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

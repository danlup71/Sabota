module Tests._001_ValidateArguments

open Sabota.Types.MutationTypes
open Xunit
open Sabota.Application.Args
open TestApp

[<Fact>]
let ``01. when command line specifies test project, solution root, and file to mutate, requirements are satisfied`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f file.fs"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsTarget_Contains ["file.fs"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution_root")

[<Fact>]
let ``02. when command line specifies test project, solution root, and directory to mutate, requirements are satisfied`` () =
    // Arrange
    "-t test.fsproj -s solution_root -d src_dir"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsDirectory_Contains ["src_dir"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution_root")

[<Fact>]
let ``03. when both file and directory targets are specified, conflict is reported`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f file.fs -d src_dir"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsError_Contains "mutually exclusive"

[<Fact>]
let ``04. when no mutation target is specified, parse succeeds with missing target`` () =
    // Arrange
    "-t test.fsproj -s solution_root"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()

[<Fact>]
let ``05. when test project is omitted, parse succeeds without it`` () =
    // Arrange
    "-s solution_root -f file.fs"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsTestProject None

[<Fact>]
let ``06. when solution root is omitted, parse succeeds without it`` () =
    // Arrange
    "-t test.fsproj -f file.fs"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsSolutionRoot None

[<Fact>]
let ``07. when no arguments are provided, parse succeeds with all values missing`` () =
    // Arrange
    ""
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()
    |> TestApp.Assert_ArgsTestProject_IsMissing()
    |> TestApp.Assert_ArgsSolutionRoot_IsMissing()

[<Fact>]
let ``08. when unknown arguments are present, they are ignored`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f file.fs -x unknown"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsTarget_Contains ["file.fs"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution_root")

[<Fact>]
let ``09. when arguments are in different order, all are recognized`` () =
    // Arrange
    "-f file.fs -t test.fsproj -s solution_root"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsTarget_Contains ["file.fs"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution_root")

[<Fact>]
let ``10. when specified files do not exist, validation fails`` () =
    // Arrange
    let ioMock = IoMock.Create()
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO "C:\\nonexistent\\test.fsproj" "C:\\nonexistent\\solution" (Files ["C:\\nonexistent\\file.fs"])
    // Assert
    |> TestApp.Assert_ValidateError_Contains "not found"

[<Fact>]
let ``11. when specified files exist, validation passes`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.FileFsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj "<Project/>" [| "let x = 1" |]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Files [ioMock.File[0]])
    // Assert
    |> TestApp.Assert_MinimalRequirementsMet()

[<Fact>]
let ``12. when a file has wrong extension, validation requires .fs`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.FileCsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj "<Project/>" [| "let x = 1" |]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Files [ioMock.File[0]])
    // Assert
    |> TestApp.Assert_ValidateError_Contains ".fs"

[<Fact>]
let ``13. when test project has wrong extension, validation requires .fsproj`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource "test.csproj" [| Stub.FileFsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj "<Project/>" [| "let x = 1" |]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Files [ioMock.File[0]])
    // Assert
    |> TestApp.Assert_ValidateError_Contains ".fsproj"

[<Fact>]
let ``14. when specified directory exists, validation passes`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [||]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj "<Project/>" [||]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Directories [Stub.TestSourceDirectory])
    // Assert
    |> TestApp.Assert_MinimalRequirementsMet()

[<Fact>]
let ``15. when specified directory does not exist, validation fails`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [||]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj "<Project/>" [||]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Directories [Stub.NonExistentDirName])
    // Assert
    |> TestApp.Assert_ValidateError_Contains "Directory not found"

[<Fact>]
let ``16. when file target is a relative path, it is recognized`` () =
    // Arrange
    "-t test.fsproj -s solution -f file.fs"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsTarget_Contains ["file.fs"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution")

[<Fact>]
let ``17. when directory target is a relative path, it is recognized`` () =
    // Arrange
    "-t test.fsproj -s solution -d src"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsDirectory_Contains ["src"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution")

[<Fact>]
let ``18. when only test project is provided, solution and target are missing`` () =
    // Arrange
    "-t test.fsproj"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot_IsMissing()

[<Fact>]
let ``19. when solution root is omitted, a file target still parses`` () =
    // Arrange
    $"-t {Stub.TestProjectName} -f {Stub.FileFsName}"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsSolutionRoot None

[<Fact>]
let ``20. when specified paths are missing, validation reports them as not found`` () =
    // Arrange
    let ioMock = IoMock.Create()
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO "C:\\no\\test.fsproj" "C:\\no\\solution" (Files ["C:\\no\\file.fs"])
    // Assert
    |> TestApp.Assert_ValidateError_Contains "not found"

[<Fact>]
let ``21. when multiple files are comma-separated, all are recognized`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f file1.fs,file2.fs,file3.fs"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 3
    |> TestApp.Assert_ArgsTarget_Contains ["file1.fs"; "file2.fs"; "file3.fs"]

[<Fact>]
let ``22. when comma-separated files contain spaces, they are trimmed`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f \"file1.fs , file2.fs , file3.fs\""
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 3
    |> TestApp.Assert_ArgsTarget_Contains ["file1.fs"; "file2.fs"; "file3.fs"]

[<Fact>]
let ``23. when multiple files are specified, all must exist`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.File1FsName; Stub.File2FsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| ""; "" |]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Files (ioMock.File |> Array.toList))
    // Assert
    |> TestApp.Assert_MinimalRequirementsMet()

[<Fact>]
let ``24. when one file in a list does not exist, validation fails`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.File1FsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| "" |]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Files [ioMock.File[0]; Stub.NonExistentFsName])
    // Assert
    |> TestApp.Assert_ValidateError_Contains "File not found"

[<Fact>]
let ``25. when one file in a list has wrong extension, validation fails`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.File1FsName; Stub.FileCsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| ""; "" |]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Files (ioMock.File |> Array.toList))
    // Assert
    |> TestApp.Assert_ValidateError_Contains ".fs"

[<Fact>]
let ``26. when only test project is given, solution and target are absent`` () =
    // Arrange
    "-t test.fsproj"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot_IsMissing()

[<Fact>]
let ``27. when only solution root is given, test project and target are absent`` () =
    // Arrange
    "-s solution_root"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()
    |> TestApp.Assert_ArgsTestProject_IsMissing()
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution_root")

[<Fact>]
let ``28. when command line is empty, all configuration values are absent`` () =
    // Arrange
    ""
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()
    |> TestApp.Assert_ArgsTestProject_IsMissing()
    |> TestApp.Assert_ArgsSolutionRoot_IsMissing()

[<Fact>]
let ``29. when multiple directories are comma-separated, all are recognized`` () =
    // Arrange
    "-t test.fsproj -s solution_root -d dir1,dir2,dir3"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 3
    |> TestApp.Assert_ArgsDirectory_Contains ["dir1"; "dir2"; "dir3"]

[<Fact>]
let ``30. when comma-separated directories contain spaces, they are trimmed`` () =
    // Arrange
    "-t test.fsproj -s solution_root -d \"dir1 , dir2 , dir3\""
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 3
    |> TestApp.Assert_ArgsDirectory_Contains ["dir1"; "dir2"; "dir3"]

[<Fact>]
let ``31. when multiple directories exist, validation passes`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [||]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddDirectory Stub.Dir1Name
        |> IoMock.AddDirectory Stub.Dir2Name
        |> IoMock.AddFileToPrj Stub.TestProjectContent [||]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Directories [Stub.Dir1Name; Stub.Dir2Name])
    // Assert
    |> TestApp.Assert_MinimalRequirementsMet()

[<Fact>]
let ``32. when one directory in a list does not exist, validation fails`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [||]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddDirectory Stub.Dir1Name
        |> IoMock.AddFileToPrj Stub.TestProjectContent [||]
    // Act
    TestApp.Validate ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestSourceDirectory (Directories [Stub.Dir1Name; Stub.NonExistentDirName])
    // Assert
    |> TestApp.Assert_ValidateError_Contains "Directory not found"

[<Fact>]
let ``33. when searching a directory tree, .fs files in nested folders are found`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let srcDir = Stub.TestSourceDirectory
    let subDir = io.Path.Combine srcDir "sub1"
    let nestedSubDir = io.Path.Combine subDir "sub2"
    io.Directory.Create nestedSubDir
    io.File.WriteAllText (io.Path.Combine srcDir "top.fs") "let x = 1"
    io.File.WriteAllText (io.Path.Combine subDir "mid.fs") "let x = 1"
    io.File.WriteAllText (io.Path.Combine nestedSubDir "deep.fs") "let x = 1"
    io.File.WriteAllText (io.Path.Combine subDir "readme.txt") "content"
    // Act
    Sabota.Infrastructure.Files.discoverFiles io (Directories [srcDir])
    // Assert
    |> TestApp.Assert_FileCount 3
    |> TestApp.Assert_FileNamesContain ["top.fs"; "mid.fs"; "deep.fs"]
    |> TestApp.Assert_FileNamesNotContain "readme.txt"

[<Fact>]
let ``34. when searching multiple directory trees, all .fs files are collected`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let project1 = io.Path.Combine Stub.TestSourceDirectory "project1"
    let project1Source = io.Path.Combine project1 "src"
    let project2 = io.Path.Combine Stub.TestSourceDirectory "project2"
    let project2Library = io.Path.Combine project2 "lib"
    io.Directory.Create project1Source
    io.Directory.Create project2Library
    io.File.WriteAllText (io.Path.Combine project1 "main.fs") "let x = 1"
    io.File.WriteAllText (io.Path.Combine project1Source "util.fs") "let x = 1"
    io.File.WriteAllText (io.Path.Combine project2 "core.fs") "let x = 1"
    io.File.WriteAllText (io.Path.Combine project2Library "helper.fs") "let x = 1"
    // Act
    Sabota.Infrastructure.Files.discoverFiles io (Directories [project1; project2])
    // Assert
    |> TestApp.Assert_FileCount 4
    |> TestApp.Assert_FileNamesContain ["main.fs"; "util.fs"; "core.fs"; "helper.fs"]

[<Fact>]
let ``35. when a single directory is specified, it forms a list of one`` () =
    // Arrange
    "-t test.fsproj -s solution_root -d single_dir"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsDirectory_Contains ["single_dir"]

[<Fact>]
let ``36. when -config flag is provided, the config path is parsed`` () =
    // Arrange
    "-t test.fsproj -s solution_root -config custom.json"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_IsMissing()
    |> TestApp.Assert_ArgsConfigPath (Some "custom.json")

[<Fact>]
let ``37. when -config flag is omitted, the config path is absent`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f file.fs"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsConfigPath None

[<Fact>]
let ``38. when -config flag points to a custom config file, that config is loaded`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let customConfigPath = ioMock.InMemoryFileSystem.IO.Path.Combine Stub.TestSourceDirectory Stub.CustomConfigFileName
    let json =
        "{\n" +
        "    \"testProject\": \"custom_test.fsproj\",\n" +
        "    \"solutionRoot\": \"custom_solution\",\n" +
        sprintf "    \"timeout\": %d,\n" Stub.DefaultTestTimeoutSeconds +
        "    \"file\": \"\",\n" +
        "    \"directory\": \"\",\n" +
        "    \"categories\":\n" +
        "    {\n" +
        "        \"Equality\": true\n" +
        "    }\n" +
        "}"
    ioMock.InMemoryFileSystem.AddFile customConfigPath json
    // Act
    let result = Sabota.Application.Config.loadConfig ioMock.InMemoryFileSystem.IO customConfigPath
    // Assert
    match result with
    | Ok config ->
        Assert.EndsWith("custom_test.fsproj", config.TestProject)
        Assert.EndsWith("custom_solution", config.SolutionRoot)
    | Error err ->
        Assert.Fail($"Expected Ok config, but got Error: {err}")    

[<Fact>]
let ``39. when -config is combined with other flags, all are recognized`` () =
    // Arrange
    "-t test.fsproj -s solution_root -f file.fs -c Equality -config custom.json"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ArgsTarget_Size 1
    |> TestApp.Assert_ArgsTarget_Contains ["file.fs"]
    |> TestApp.Assert_ArgsTestProject (Some "test.fsproj")
    |> TestApp.Assert_ArgsSolutionRoot (Some "solution_root")
    |> TestApp.Assert_ArgsConfigPath (Some "custom.json")

[<Fact>]
let ``40. when --help flag is provided, help is requested`` () =
    // Arrange
    "--help"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsHelp()

[<Fact>]
let ``41. when help command is provided, help is requested`` () =
    // Arrange
    "help"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsHelp()

[<Fact>]
let ``42. when --version flag is provided, version is requested`` () =
    // Arrange
    "--version"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsVersion()

[<Fact>]
let ``43. when help takes precedence over other arguments, help is returned`` () =
    // Arrange
    "--help -t test.fsproj -s solution_root"
    |> TestApp.ParseCommandLine
    // Act
    |> parseArgs
    // Assert
    |> TestApp.Assert_ParseResult_IsHelp()

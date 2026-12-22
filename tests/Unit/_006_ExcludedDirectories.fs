module Tests._006_ExcludedDirectories

open System.IO
open Xunit
open Sabota.Files
open TestApp

// --- Tests for production isExcludedFile logic ---

[<Theory>]
[<InlineData("src/debug/Module.fs")>]
[<InlineData("src\\debug\\Module.fs")>]
let ``01. when file is in debug directory, it is excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.True

[<Theory>]
[<InlineData("src/release/Module.fs")>]
[<InlineData("src\\release\\Module.fs")>]
let ``02. when file is in release directory, it is excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.True

[<Theory>]
[<InlineData("src/bin/Module.fs")>]
[<InlineData("src\\bin\\Module.fs")>]
let ``03. when file is in bin directory, it is excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.True

[<Theory>]
[<InlineData("src/obj/Module.fs")>]
[<InlineData("src\\obj\\Module.fs")>]
let ``04. when file is in obj directory, it is excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.True

[<Theory>]
[<InlineData("src/Debug/Module.fs")>]
[<InlineData("src/DEBUG/Module.fs")>]
[<InlineData("src/Release/Module.fs")>]
[<InlineData("src/RELEASE/Module.fs")>]
[<InlineData("src/Bin/Module.fs")>]
[<InlineData("src/Obj/Module.fs")>]
let ``05. when directory name has mixed case, it is still excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.True

[<Theory>]
[<InlineData("src/project/debug/Module.fs")>]
[<InlineData("src/project/release/sub/Module.fs")>]
[<InlineData("a/b/c/d/bin/Module.fs")>]
let ``06. when excluded directory is deeply nested, it is excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.True

[<Theory>]
[<InlineData("src/Module.fs")>]
[<InlineData("src/project/Module.fs")>]
[<InlineData("src/project/sub/Module.fs")>]
let ``07. when file is in a normal directory, it is not excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.False

[<Theory>]
[<InlineData("src/debugger/Module.fs")>]
[<InlineData("src/releases/Module.fs")>]
[<InlineData("src/binary/Module.fs")>]
[<InlineData("src/object/Module.fs")>]
let ``08. when directory name is similar to excluded, it is not excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.False

[<Theory>]
[<InlineData("src/debug.fs")>]
[<InlineData("src/module/debug.fs")>]
let ``09. when file name matches excluded directory name, it is not excluded`` (file : string) =
    // Arrange
    file
    // Act
    |> isExcludedFile
    // Assert
    |> Assert.False

// --- Tests for copyDirectoryRecursive excluded directories ---

[<Fact>]
let ``10. when copying directory tree, bin and obj are skipped`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let directoryStructure =
        TestApp.CreateCopyDirectoryStructure(
            ioMock.InMemoryFileSystem.IO,
            Stub.TestSourceDirectory,
            Stub.CopyTestSourceDirectoryName,
            Stub.CopyTestTargetDirectoryName,
            [ { RelativeDirectory = "bin"; FileName = "file.dll"; Content = "dll" }
              { RelativeDirectory = "obj"; FileName = "file.o"; Content = "o" }
              { RelativeDirectory = "src"; FileName = "Module.fs"; Content = "module" } ])

    // Act
    copyDirectoryRecursiveWithIO ioMock.InMemoryFileSystem.IO directoryStructure.SourceDirectory directoryStructure.TargetDirectory

    // Assert
    directoryStructure.TargetDirectory
    |> TestApp.Assert_CopiedDirectoryStructure ioMock.InMemoryFileSystem.IO
        { ExcludedDirectories = [ "bin"; "obj" ]
          IncludedDirectories = [ "src" ]
          IncludedFiles = [ Path.Combine("src", "Module.fs") ] }

[<Fact>]
let ``11. when copying directory tree, debug and release are skipped`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let directoryStructure =
        TestApp.CreateCopyDirectoryStructure(
            ioMock.InMemoryFileSystem.IO,
            Stub.TestSourceDirectory,
            Stub.CopyTestSourceDirectoryName,
            Stub.CopyTestTargetDirectoryName,
            [ { RelativeDirectory = "debug"; FileName = "Module.fs"; Content = "debug" }
              { RelativeDirectory = "release"; FileName = "Module.fs"; Content = "release" }
              { RelativeDirectory = "src"; FileName = "Module.fs"; Content = "module" } ])

    // Act
    copyDirectoryRecursiveWithIO ioMock.InMemoryFileSystem.IO directoryStructure.SourceDirectory directoryStructure.TargetDirectory

    // Assert
    directoryStructure.TargetDirectory
    |> TestApp.Assert_CopiedDirectoryStructure ioMock.InMemoryFileSystem.IO
        { ExcludedDirectories = [ "debug"; "release" ]
          IncludedDirectories = [ "src" ]
          IncludedFiles = [] }

[<Fact>]
let ``12. when copying directory tree, dot-prefixed directories are skipped`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let directoryStructure =
        TestApp.CreateCopyDirectoryStructure(
            ioMock.InMemoryFileSystem.IO,
            Stub.TestSourceDirectory,
            Stub.CopyTestSourceDirectoryName,
            Stub.CopyTestTargetDirectoryName,
            [ { RelativeDirectory = ".git"; FileName = "config"; Content = "git" }
              { RelativeDirectory = ".vs"; FileName = "config"; Content = "vs" }
              { RelativeDirectory = "src"; FileName = "Module.fs"; Content = "module" } ])

    // Act
    copyDirectoryRecursiveWithIO ioMock.InMemoryFileSystem.IO directoryStructure.SourceDirectory directoryStructure.TargetDirectory

    // Assert
    directoryStructure.TargetDirectory
    |> TestApp.Assert_CopiedDirectoryStructure ioMock.InMemoryFileSystem.IO
        { ExcludedDirectories = [ ".git"; ".vs" ]
          IncludedDirectories = [ "src" ]
          IncludedFiles = [] }

[<Fact>]
let ``13. when copying directory tree, root files are included`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let directoryStructure =
        TestApp.CreateCopyDirectoryStructure(
            ioMock.InMemoryFileSystem.IO,
            Stub.TestSourceDirectory,
            Stub.CopyTestSourceDirectoryName,
            Stub.CopyTestTargetDirectoryName,
            [ { RelativeDirectory = ""; FileName = "Module.fs"; Content = "module" }
              { RelativeDirectory = ""; FileName = "Module2.fs"; Content = "module2" } ])

    // Act
    copyDirectoryRecursiveWithIO ioMock.InMemoryFileSystem.IO directoryStructure.SourceDirectory directoryStructure.TargetDirectory

    // Assert
    directoryStructure.TargetDirectory
    |> TestApp.Assert_CopiedDirectoryStructure ioMock.InMemoryFileSystem.IO
        { ExcludedDirectories = []
          IncludedDirectories = []
          IncludedFiles = [ "Module.fs"; "Module2.fs" ] }

[<Fact>]
let ``14. when copying directory tree, nested non-excluded directories are included`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let directoryStructure =
        TestApp.CreateCopyDirectoryStructure(
            ioMock.InMemoryFileSystem.IO,
            Stub.TestSourceDirectory,
            Stub.CopyTestSourceDirectoryName,
            Stub.CopyTestTargetDirectoryName,
            [ { RelativeDirectory = Path.Combine("src", "sub", "deep"); FileName = "Module.fs"; Content = "deep" } ])

    // Act
    copyDirectoryRecursiveWithIO ioMock.InMemoryFileSystem.IO directoryStructure.SourceDirectory directoryStructure.TargetDirectory

    // Assert
    directoryStructure.TargetDirectory
    |> TestApp.Assert_CopiedDirectoryStructure ioMock.InMemoryFileSystem.IO
        { ExcludedDirectories = []
          IncludedDirectories = []
          IncludedFiles = [ Path.Combine("src", "sub", "deep", "Module.fs") ] }

[<Fact>]
let ``15. when copying directory tree, sabota and CoverageResults are skipped`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let directoryStructure =
        TestApp.CreateCopyDirectoryStructure(
            ioMock.InMemoryFileSystem.IO,
            Stub.TestSourceDirectory,
            Stub.CopyTestSourceDirectoryName,
            Stub.CopyTestTargetDirectoryName,
            [ { RelativeDirectory = "sabota"; FileName = "result.json"; Content = "result" }
              { RelativeDirectory = "CoverageResults"; FileName = "coverage.xml"; Content = "coverage" } ])

    // Act
    copyDirectoryRecursiveWithIO ioMock.InMemoryFileSystem.IO directoryStructure.SourceDirectory directoryStructure.TargetDirectory

    // Assert
    directoryStructure.TargetDirectory
    |> TestApp.Assert_CopiedDirectoryStructure ioMock.InMemoryFileSystem.IO
        { ExcludedDirectories = [ "sabota"; "CoverageResults" ]
          IncludedDirectories = []
          IncludedFiles = [] }

[<Fact>]
let ``16. when copying a test project, nested subdirectories are included`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Path.Combine("src", "deep", "Module.fs") |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddDirectoriesUnder Stub.TestSourceDirectory [ Path.Combine("src", "deep") ]
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| "module Module" |]

    // Act
    let copiedProject = copyProjectToWorkFolderWithIO ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

    // Assert
    IoMock.Assert_Exist_File copiedProject (Path.Combine("src", "deep", "Module.fs")) ioMock

module IoMock

open System
open System.IO
open System.Xml.Linq
open Xunit
open Sabota.Types.MutationCandidates
open Sabota.Types.MutationTypes
open TestApp

type InMemoryFileSystem = {
    IO : Sabota.Types.IoTypes.IOS
    AddDirectory : string -> unit
    AddFile : string -> string -> unit
    GetFileContent : string -> string option
}

type IoMockObject = {
    InMemoryFileSystem : InMemoryFileSystem
    mutable Project : string
    mutable File : string array
    mutable Mutations : Mutation list
}

/// Create an isolated filesystem whose files and directories are stored in memory.
let private createInMemoryFileSystem () : InMemoryFileSystem =
    let mutable directories = Set.empty
    let mutable files = Map.empty
    let tempDirectory = Path.GetFullPath(Path.GetTempPath())

    let path : Sabota.Types.IoTypes.PathOperations =
        { Combine = fun first second -> Path.Combine(first, second)
          ChangeExtension = fun filePath extension -> Path.ChangeExtension(filePath, extension)
          GetDirectoryName = fun filePath -> Path.GetDirectoryName filePath |> Option.ofObj
          GetFileName = fun filePath -> Path.GetFileName filePath
          GetFullPath = fun filePath -> Path.GetFullPath(filePath, tempDirectory)
          GetRelativePath = fun fromPath toPath -> Path.GetRelativePath(fromPath, toPath)
          GetTempPath = fun () -> Path.GetTempPath()
          IsPathRooted = fun filePath -> Path.IsPathRooted filePath }

    let isDescendantOf (directory : string) (pathToCheck : string) =
        let relativePath = path.GetRelativePath directory pathToCheck
        relativePath <> "."
        && relativePath <> ".."
        && not (relativePath.StartsWith(".." + string Path.DirectorySeparatorChar, StringComparison.Ordinal))
        && not (path.IsPathRooted relativePath)

    let addDirectoryAndParents directory =
        let rec addDirectory currentDirectory =
            if not (Set.contains currentDirectory directories) then
                directories <- Set.add currentDirectory directories

                match path.GetDirectoryName currentDirectory with
                | Some parentDirectory when not (String.IsNullOrEmpty parentDirectory) && parentDirectory <> currentDirectory ->
                    addDirectory parentDirectory
                | _ -> ()

        addDirectory directory

    let directory : Sabota.Types.IoTypes.DirectoryOperations =
        { Create = addDirectoryAndParents
          Delete = fun deletedDirectory recursive ->
              let hasChildren =
                  directories |> Set.exists (isDescendantOf deletedDirectory)
                  || files |> Map.exists (fun filePath _ -> isDescendantOf deletedDirectory filePath)

              if hasChildren && not recursive then
                  raise (IOException $"Directory is not empty: {deletedDirectory}")

              directories <- Set.filter (fun existingDirectory ->
                  existingDirectory <> deletedDirectory
                  && not (isDescendantOf deletedDirectory existingDirectory)) directories

              if recursive then
                  files <- Map.filter (fun filePath _ -> not (isDescendantOf deletedDirectory filePath)) files
          Exists = fun directoryPath -> Set.contains directoryPath directories
          GetCurrentDirectory = fun () -> tempDirectory
          GetDirectories = fun parentDirectory ->
              directories
              |> Set.filter (fun childDirectory -> path.GetDirectoryName childDirectory = Some parentDirectory)
              |> Set.toArray
          GetFiles = fun parentDirectory pattern searchOption ->
              let matchesPattern (fileName : string) =
                  pattern = "*"
                  || fileName.Equals(pattern, StringComparison.OrdinalIgnoreCase)
                  || (pattern.StartsWith("*.", StringComparison.Ordinal)
                      && fileName.EndsWith(pattern.Substring(1), StringComparison.OrdinalIgnoreCase))

              files
              |> Map.toSeq
              |> Seq.map fst
              |> Seq.filter (fun filePath ->
                  let isInRequestedDirectory =
                      match searchOption with
                      | SearchOption.TopDirectoryOnly -> path.GetDirectoryName filePath = Some parentDirectory
                      | SearchOption.AllDirectories ->
                          path.GetDirectoryName filePath = Some parentDirectory
                          || isDescendantOf parentDirectory filePath
                      | _ -> false

                  isInRequestedDirectory && matchesPattern (path.GetFileName filePath))
              |> Seq.toArray }

    let file : Sabota.Types.IoTypes.FileOperations =
        { Copy = fun source target overwrite ->
              match Map.tryFind source files with
              | None -> raise (FileNotFoundException($"File not found: {source}"))
              | Some _ when Map.containsKey target files && not overwrite ->
                  raise (IOException $"File already exists: {target}")
              | Some content -> files <- Map.add target content files
          Exists = fun filePath -> Map.containsKey filePath files
          LoadXmlDocument = fun filePath -> XDocument.Parse(Map.find filePath files)
          Move = fun source target ->
              let content = Map.find source files
              files <- files |> Map.remove source |> Map.add target content
          ReadAllText = fun filePath -> Map.find filePath files
          SaveXmlDocument = fun filePath document -> files <- Map.add filePath (document.ToString()) files
          WriteAllText = fun filePath content -> files <- Map.add filePath content files }

    let io : Sabota.Types.IoTypes.IOS = { Path = path; Directory = directory; File = file }

    { IO = io
      AddDirectory = addDirectoryAndParents
      AddFile = fun filePath content -> files <- Map.add filePath content files
      GetFileContent = fun filePath -> Map.tryFind filePath files }

let Create () : IoMockObject =
    let inMemoryFileSystem = createInMemoryFileSystem ()
    { InMemoryFileSystem = inMemoryFileSystem
      Project = String.Empty
      File = [||]
      Mutations = [] }

let AddDirectory directory (ioMock: IoMockObject) : IoMockObject =
    ioMock.InMemoryFileSystem.AddDirectory directory
    ioMock

let AddFile file content (ioMock: IoMockObject) : IoMockObject =
    ioMock.InMemoryFileSystem.AddFile file content
    ioMock

let AddDirectoriesUnder directory (relativeDirectories: string list) (ioMock: IoMockObject) : IoMockObject =
    relativeDirectories
    |> List.iter (fun relativeDirectory ->
        ioMock.InMemoryFileSystem.IO.Path.Combine directory relativeDirectory
        |> ioMock.InMemoryFileSystem.IO.Directory.Create)
    ioMock

let AddFileToPrj projectContent (fileContents: string array) (ioMock: IoMockObject) : IoMockObject =
    if ioMock.File.Length <> fileContents.Length then
        invalidArg (nameof fileContents) "Each initialized source file must have matching content."

    ioMock.InMemoryFileSystem.AddFile ioMock.Project projectContent
    Array.iter2 ioMock.InMemoryFileSystem.AddFile ioMock.File fileContents
    ioMock

let Assert_Exist_Project project (ioMock: IoMockObject) =
    Assert.True(ioMock.InMemoryFileSystem.IO.File.Exists project)

let Assert_Not_Exist_Folder folder (ioMock: IoMockObject) =
    Assert.False(ioMock.InMemoryFileSystem.IO.Directory.Exists folder)

let Assert_Exist_File project file (ioMock: IoMockObject) =
    let projectDirectory =
        ioMock.InMemoryFileSystem.IO.Path.GetDirectoryName project
        |> Option.defaultValue ""
    let filePath = ioMock.InMemoryFileSystem.IO.Path.Combine projectDirectory file
    Assert.True(ioMock.InMemoryFileSystem.IO.File.Exists filePath)

let Assert_File_Content project file content (ioMock: IoMockObject) =
    let projectDirectory =
        ioMock.InMemoryFileSystem.IO.Path.GetDirectoryName project
        |> Option.defaultValue ""
    let filePath = ioMock.InMemoryFileSystem.IO.Path.Combine projectDirectory file
    Assert.Equal(Some content, ioMock.InMemoryFileSystem.GetFileContent filePath)

let Assert_File_Content_Equal filePath expectedContent (ioMock: IoMockObject) : IoMockObject =
    Assert.Equal(Some expectedContent, ioMock.InMemoryFileSystem.GetFileContent filePath)
    ioMock

let Assert_File_Content_Contains project file expectedContent (ioMock: IoMockObject) =
    let projectDirectory =
        ioMock.InMemoryFileSystem.IO.Path.GetDirectoryName project
        |> Option.defaultValue ""
    let filePath = ioMock.InMemoryFileSystem.IO.Path.Combine projectDirectory file

    match ioMock.InMemoryFileSystem.GetFileContent filePath with
    | Some content -> Assert.Contains(expectedContent, content)
    | None -> Assert.Fail($"Expected file content to be available: {filePath}")

let Assert_File_Content_Not_Contains project file excludedContent (ioMock: IoMockObject) =
    let projectDirectory =
        ioMock.InMemoryFileSystem.IO.Path.GetDirectoryName project
        |> Option.defaultValue ""
    let filePath = ioMock.InMemoryFileSystem.IO.Path.Combine projectDirectory file

    match ioMock.InMemoryFileSystem.GetFileContent filePath with
    | Some content -> Assert.DoesNotContain(excludedContent, content)
    | None -> Assert.Fail($"Expected file content to be available: {filePath}")

let InitializeProject projectName projectContent (ioMock: IoMockObject) : IoMockObject =
    let workingDirectory = ioMock.InMemoryFileSystem.IO.Directory.GetCurrentDirectory()
    ioMock.Project <- ioMock.InMemoryFileSystem.IO.Path.Combine workingDirectory projectName
    ioMock.InMemoryFileSystem.AddFile ioMock.Project projectContent
    ioMock

let InitializeSource project (files: string array) (ioMock: IoMockObject) : IoMockObject =
    ioMock.Project <- ioMock.InMemoryFileSystem.IO.Path.Combine Stub.TestSourceDirectory project
    ioMock.File <-
        files
        |> Array.map (fun file -> ioMock.InMemoryFileSystem.IO.Path.Combine Stub.TestSourceDirectory file)
    ioMock

let GenerateMutationList source (mutationKind: MutationKind) (ioMock: IoMockObject) : IoMockObject =
    ioMock.Mutations <-
        source
        |> TestApp.parseSource
        |> fun parsedInput ->
            Sabota.Discovery.Visitor.findMutationCandidatesWithSource
                []
                Map.empty
                Stub.AllMutationCategories
                ioMock.File[0]
                source
                parsedInput
        |> List.filter (fun candidate -> candidate.Kind = mutationKind)
        |> List.map (Sabota.Types.MutationDefinitions.enrich Map.empty)
    ioMock
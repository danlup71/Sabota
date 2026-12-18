module Sabota.Types.IO

open System.IO
open System.Xml.Linq

type PathOperations =
    { Combine: string -> string -> string
      ChangeExtension: string -> string -> string
      GetDirectoryName: string -> string option
      GetFileName: string -> string
      GetFullPath: string -> string
      GetRelativePath: string -> string -> string
      GetTempPath: unit -> string
      IsPathRooted: string -> bool }

type DirectoryOperations =
    { Create: string -> unit
      Delete: string -> bool -> unit
      Exists: string -> bool
      GetCurrentDirectory: unit -> string
      GetDirectories: string -> string array
      GetFiles: string -> string -> SearchOption -> string array }

type FileOperations =
    { Copy: string -> string -> bool -> unit
      Exists: string -> bool
      LoadXmlDocument: string -> XDocument
      Move: string -> string -> unit
      ReadAllText: string -> string
      SaveXmlDocument: string -> XDocument -> unit
      WriteAllText: string -> string -> unit }

type IO =
    { Path: PathOperations
      Directory: DirectoryOperations
      File: FileOperations }

let system : IO =
    { Path =
        { Combine = fun first second -> Path.Combine(first, second)
          ChangeExtension = fun path extension -> Path.ChangeExtension(path, extension)
          GetDirectoryName = fun path -> Path.GetDirectoryName path |> Option.ofObj
          GetFileName = fun path -> Path.GetFileName path
          GetFullPath = fun path -> Path.GetFullPath path
          GetRelativePath = fun fromPath toPath -> Path.GetRelativePath(fromPath, toPath)
          GetTempPath = fun () -> Path.GetTempPath()
          IsPathRooted = fun path -> Path.IsPathRooted path }
      Directory =
        { Create = fun path -> Directory.CreateDirectory(path) |> ignore
          Delete = fun path recursive -> Directory.Delete(path, recursive)
          Exists = fun path -> Directory.Exists path
          GetCurrentDirectory = fun () -> Directory.GetCurrentDirectory()
          GetDirectories = fun path -> Directory.GetDirectories path
          GetFiles = fun path pattern searchOption -> Directory.GetFiles(path, pattern, searchOption) }
      File =
        { Copy = fun source target overwrite -> File.Copy(source, target, overwrite)
          Exists = fun path -> File.Exists path
          LoadXmlDocument = fun path -> XDocument.Load path
          Move = fun source target -> File.Move(source, target)
          ReadAllText = fun path -> File.ReadAllText path
          SaveXmlDocument = fun path document -> document.Save path
          WriteAllText = fun path content -> File.WriteAllText(path, content) } }
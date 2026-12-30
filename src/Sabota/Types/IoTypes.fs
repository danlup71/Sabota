module Sabota.Types.IoTypes

open System.IO  // TODO danlup is for SearchOption
open System.Xml.Linq
open Sabota.Types.AliasTypes

type PathOperations =
    { Combine: FileSystemPath -> FileSystemPath -> FileSystemPath
      ChangeExtension: FileSystemPath -> string -> FileSystemPath
      GetDirectoryName: FileSystemPath -> FileSystemPath option
      GetFileName: FileSystemPath -> string
      GetFullPath: FileSystemPath -> FileSystemPath
      GetRelativePath: FileSystemPath -> FileSystemPath -> FileSystemPath
      GetTempPath: unit -> FileSystemPath
      IsPathRooted: FileSystemPath -> bool }

type DirectoryOperations =
    { Create: FileSystemPath -> unit
      Delete: FileSystemPath -> bool -> unit
      Exists: FileSystemPath -> bool
      GetCurrentDirectory: unit -> FileSystemPath
      GetDirectories: FileSystemPath -> FileSystemPath array
      GetFiles: FileSystemPath -> string -> SearchOption -> FileSystemPath array }

type FileOperations =
    { Copy: FileSystemPath -> FileSystemPath -> bool -> unit
      Exists: FileSystemPath -> bool
      LoadXmlDocument: FileSystemPath -> XDocument
      Move: FileSystemPath -> FileSystemPath -> unit
      ReadAllText: FileSystemPath -> string
      SaveXmlDocument: FileSystemPath -> XDocument -> unit
      WriteAllText: FileSystemPath -> string -> unit }

type IOS =
    { Path: PathOperations
      Directory: DirectoryOperations
      File: FileOperations }
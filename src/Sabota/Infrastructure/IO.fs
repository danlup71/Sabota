module Sabota.Infrastructure.IO

open System.IO
open System.Xml.Linq
open Sabota.Types.IoTypes

let io: IOS =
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
// expect: links made|tree removed|link removed|marker kept|empty path ok|missing path ok
import Ashes.IO
import Ashes.IO.Directory
import Ashes.IO.File
import Ashes.IO.Process
import Ashes.Text
let done r =
    match r with
        | Error(_) -> false
        | Ok(_) -> true

let runs program arguments =
    match Ashes.IO.Process.spawn(program)(arguments) with
        | Error(_) -> false
        | Ok(process) -> Ashes.IO.Process.waitForExit(process) == 0

let shell = "C:\\windows\\system32\\cmd.exe"

let onWindows =
    match Ashes.IO.File.exists(shell) with
        | Ok(found) -> found
        | Error(_) -> false

let linkCommands = "@mklink /D removed-tree\\tree\\link ..\\outside >nul\r\n@mklink /D removed-tree\\tree\\up .. >nul\r\n@mklink /D removed-tree\\root-link outside >nul\r\n"

let unixLink target name = runs("/bin/ln")(["-s", target, name])

let removed path =
    path
    |> Ashes.IO.Directory.removeTree
    |> done

let choose good text other =
    if good
    then text
    else other

let made =
    removed("removed-tree") && done(Ashes.IO.Directory.createAll("removed-tree/outside")) && done(Ashes.IO.Directory.createAll("removed-tree/tree/åäö 日本語/nested"))

let written =
    done(Ashes.IO.File.writeText("removed-tree/outside/marker")("kept")) && done(Ashes.IO.File.writeText("removed-tree/tree/.hidden")("text"))

let commanded =
    if onWindows
    then
        done(Ashes.IO.File.writeText("removed-tree/links.bat")(linkCommands)) && runs(shell)(["/c", "removed-tree\\links.bat"])
    else unixLink("../outside")("removed-tree/tree/link") && unixLink("..")("removed-tree/tree/up") && unixLink("outside")("removed-tree/root-link")

let linked =
    match Ashes.IO.Directory.entries("removed-tree/tree") with
        | Error(_) -> false
        | Ok(names) -> Ashes.Text.join(",")(names) == ".hidden,link,up,åäö 日本語"

let links = choose(made && written && linked)("links made")("links not made")

let tree =
    choose(removed("removed-tree/tree/"))("tree removed")("tree not removed")

let root =
    choose(removed("removed-tree/root-link/"))("link removed")("link not removed")

let marker =
    match Ashes.IO.File.readText("removed-tree/outside/marker") with
        | Error(_) -> "marker lost"
        | Ok(text) -> "marker " + text

let empty =
    choose(removed(""))("empty path ok")("empty path refused")

let missing =
    choose(removed("removed-tree/missing/"))("missing path ok")("missing path refused")

let cleaned = removed("removed-tree")

[links, tree, root, marker, empty, missing]
|> Ashes.Text.join("|")
|> Ashes.IO.print

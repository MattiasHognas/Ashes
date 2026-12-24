// expect: entries refused|create refused|link moved|tree removed|root link removed|marker kept
// skip-on: win-x64
import Ashes.IO
import Ashes.IO.Directory
import Ashes.IO.File
import Ashes.IO.Process
import Ashes.Text
let done r =
    match r with
        | Error(_) -> false
        | Ok(_) -> true

let link target name =
    match Ashes.IO.Process.spawn("/bin/ln")(["-s", target, name]) with
        | Error(_) -> false
        | Ok(process) -> Ashes.IO.Process.waitForExit(process) == 0

let choose good text other =
    if good
    then text
    else other

let cleared =
    "directory-links"
    |> Ashes.IO.Directory.removeTree
    |> done

let made =
    done(Ashes.IO.Directory.createAll("directory-links/outside")) && done(Ashes.IO.Directory.createAll("directory-links/tree/nested"))

let written =
    done(Ashes.IO.File.writeText("directory-links/outside/marker")("kept")) && done(Ashes.IO.File.writeText("directory-links/tree/nested/file")("text"))

let linked = link("../../outside")("directory-links/tree/nested/link") && link("outside")("directory-links/root-link")

let listed =
    choose("directory-links/root-link"
    |> Ashes.IO.Directory.entries
    |> done)("entries followed")("entries refused")

let created =
    choose("directory-links/root-link"
    |> Ashes.IO.Directory.createAll
    |> done)("create followed")("create refused")

let moved =
    choose("directory-links/moved-link"
    |> Ashes.IO.File.replace("directory-links/root-link")
    |> done)("link moved")("link not moved")

let tree =
    choose("directory-links/tree"
    |> Ashes.IO.Directory.removeTree
    |> done)("tree removed")("tree not removed")

let root =
    choose("directory-links/moved-link"
    |> Ashes.IO.Directory.removeTree
    |> done)("root link removed")("root link not removed")

let marker =
    match Ashes.IO.File.readText("directory-links/outside/marker") with
        | Error(_) -> "marker lost"
        | Ok(text) -> "marker " + text

let cleaned =
    "directory-links"
    |> Ashes.IO.Directory.removeTree
    |> done

if cleared && made && written && linked && cleaned
then
    [listed, created, moved, tree, root, marker]
    |> Ashes.Text.join("|")
    |> Ashes.IO.print
else Ashes.IO.print("the directories or links could not be prepared")

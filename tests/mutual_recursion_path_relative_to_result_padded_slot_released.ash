// expect: q.ash
// The shape of the self-hosted compiler's relativeSourcePath: the owned result of Path.relativeTo is
// handed to the sibling continueRelativeSourcePath, whose tail call back pads that slot. It is a
// reference-counted parameter of the dispatch loop now, released at every back edge.
import Ashes.IO.Path.Style
import Ashes.IO.Path.relativeTo
import Ashes.IO.Path.separator
import Ashes.Internal.deepCopy as deepCopy
let isOutsideRoot (style: Style) relative =
    if relative == ".."
    then true
    else Ashes.Text.startsWith(relative)(".." + separator(style))

let recursive relativeSourcePath (style: Style) roots path =
    match roots with
        | [] -> None
        | root :: rest ->
            path
            |> deepCopy
            |> relativeTo(style)(root)
            |> continueRelativeSourcePath(style)(rest)(path)
and continueRelativeSourcePath (style: Style) (rest: List(Str)) (path: Str) (relative: Str) =
    if isOutsideRoot(style)(relative)
    then relativeSourcePath(style)(rest)(path)
    else Some(relative)

match relativeSourcePath(Unix)(["/a/x", "/a/y", "/a/s"])("/a/s/q.ash") with
    | Some(r) -> Ashes.IO.print(r)
    | None -> Ashes.IO.print("none")

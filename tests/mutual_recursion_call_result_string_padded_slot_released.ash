// expect: none|../qlongroot
// relativeSourcePath hands the owned string rel(root)(path) to its sibling, which has one parameter
// more. The group runs as one dispatch loop, and the sibling's tail call back fills that string's
// slot with the padding value. The slot was kept in the arena for the list beside it, so the string
// was never released; it is now a reference-counted parameter released at the back edge.
let rel (root: Str) (path: Str) = "../" + path + root

let recursive go (roots: List(Str)) (path: Str) =
    match roots with
        | [] -> None
        | root :: rest ->
            path
            |> rel(root)
            |> check(rest)(path)
and check (rest: List(Str)) (path: Str) (relative: Str) =
    if Ashes.Text.length(relative) > 6
    then Some(relative)
    else go(rest)(path)

let show (found: Maybe(Str)) =
    match found with
        | Some(r) -> r
        | None -> "none"

let first =
    "q"
    |> go(["x", "y", "s"])
    |> show

let second =
    "q"
    |> go(["x", "y", "longroot", "z"])
    |> show

Ashes.IO.print(first + "|" + second)

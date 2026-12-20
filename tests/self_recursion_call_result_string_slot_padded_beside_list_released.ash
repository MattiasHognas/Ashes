// expect: none
// The self-recursive form of a padded string slot: the which=0 arm hands the owned result of rel to
// the string parameter, the other arm pads it, and a list parameter beside it is handed on as its
// tail on one edge and unchanged on the other. The string was kept in the arena for the list's
// sake and never released; it is a reference-counted parameter now.
let rel (root: Str) (path: Str) = "../" + path + root

let recursive f (which: Int) (roots: List(Str)) (path: Str) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> None
                | root :: rest ->
                    path
                    |> rel(root)
                    |> f(1)(rest)(path)
        | _ ->
            if Ashes.Text.length(relative) > 100
            then Some(relative)
            else f(0)(roots)(path)("")

match f(0)(["x", "y", "s"])("q")("") with
    | Some(r) -> Ashes.IO.print(r)
    | None -> Ashes.IO.print("none")

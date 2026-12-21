// expect: 20
// An as-pattern binder enumerated through a mutual sibling is consed onto the sibling's fresh
// result: the cell owns that result and a copy of its tuple head, so nothing is left behind.
type Pat =
    | PAt(Int, Pat)
    | PVar(Str)
    | PAs(Pat, Str)
    | PWild

let keyOf span =
    match span with
        | Some(start) -> start
        | None -> -1

let isBinder pattern =
    match pattern with
        | PVar(_) -> true
        | _ -> false

let recursive enumerateBinders (pattern: Pat) (depth: Int) (span: Maybe(Int)) =
    match pattern with
        | PAt(start, inner) -> enumerateBinders(inner)(depth)(Some(start))
        | PVar(name) -> [(keyOf(span), name, depth)]
        | PAs(inner, alias) -> (keyOf(span), alias, depth) :: enumerateChild(inner)(depth)
        | _ -> []
and enumerateChild (pattern: Pat) (parentDepth: Int) =
    enumerateBinders(pattern)(if isBinder(pattern)
    then parentDepth
    else parentDepth + 1)(None)

let recursive binderNames (binders: List((Int, Str, Int))) =
    match binders with
        | [] -> []
        | (_key, name, _depth) :: rest -> name :: binderNames(rest)

let patternBinderNames pattern =
    None
    |> enumerateBinders(pattern)(1)
    |> binderNames

let mk i = PAs(PVar("h"))("whole" + Ashes.Text.fromInt(i))

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Collection.List.length(i
        |> mk
        |> patternBinderNames))

0
|> loop(10)
|> Ashes.IO.print

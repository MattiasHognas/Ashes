// expect: 3:whole-long-enough-7:1/3:inner-long-enough-7:1|1000
// The binder tuples consed onto a mutual sibling's fresh result are kept and read after a
// thousand further allocations: the counted cell holds its own copy of each tuple and its name.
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
    else parentDepth + 1)(Some(3))

let recursive show binders =
    match binders with
        | [] -> ""
        | (key, name, depth) :: [] -> Ashes.Text.fromInt(key) + ":" + name + ":" + Ashes.Text.fromInt(depth)
        | (key, name, depth) :: rest -> Ashes.Text.fromInt(key) + ":" + name + ":" + Ashes.Text.fromInt(depth) + "/" + show(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("junk-" + Ashes.Text.fromInt(n) :: acc)

let fresh i =
    "whole-long-enough-" + Ashes.Text.fromInt(i)
    |> PAs(PVar("inner-long-enough-" + Ashes.Text.fromInt(i)))
    |> PAt(3)

let kept =
    enumerateBinders(fresh(7))(1)(None)

let junk = churn(1000)([])

show(kept) + "|" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) |> Ashes.IO.print

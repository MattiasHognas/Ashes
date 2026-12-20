// expect: v7;|empty;|at2(v9);|2000
type Pat =
    | PAt(Int, Pat)
    | PEmpty
    | PVar(Str)

let expand pattern =
    match pattern with
        | PEmpty -> [PEmpty]
        | other -> [other]

let first patterns acc =
    match patterns with
        | [] -> []
        | pattern :: rest -> [pattern]

let recursive loop cases acc =
    match cases with
        | [] -> acc
        | (p, b) :: rest ->
            acc
            |> first(expand(p))
            |> loop(rest)

let recursive render pattern =
    match pattern with
        | PEmpty -> "empty"
        | PVar(name) -> name
        | PAt(n, inner) -> "at" + Ashes.Text.fromInt(n) + "(" + render(inner) + ")"

let recursive renderAll patterns =
    match patterns with
        | [] -> ""
        | p :: rest -> render(p) + ";" + renderAll(rest)

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let named = loop([(PEmpty, 1), (PVar("v" + Ashes.Text.fromInt(7)), 2)])([])

let empty = loop([(PVar("w" + Ashes.Text.fromInt(3)), 1), (PEmpty, 2)])([])

let nested = loop([(PAt(2)(PVar("v" + Ashes.Text.fromInt(9))), 1)])([])

let noise = churn(1000)([]) + churn(1000)([])

renderAll(named) + "|" + renderAll(empty) + "|" + renderAll(nested) + "|" + Ashes.Text.fromInt(noise) |> Ashes.IO.print

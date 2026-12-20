// expect: empty;at1(empty);at2(empty);|2000
type Pat =
    | PAt(Int, Pat)
    | PEmpty

let expand pattern =
    match pattern with
        | PEmpty -> [PEmpty]
        | other -> [other]

let firstOf patterns =
    match patterns with
        | [] -> PEmpty
        | p :: _ -> p

let step pattern = expand(pattern)

let recursive render pattern =
    match pattern with
        | PEmpty -> "empty"
        | PAt(n, inner) -> "at" + Ashes.Text.fromInt(n) + "(" + render(inner) + ")"

let recursive renderAll patterns =
    match patterns with
        | [] -> ""
        | p :: rest -> render(p) + ";" + renderAll(rest)

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let fromEmpty = step(PEmpty)

let fromPart =
    [PAt(1)(PEmpty), PAt(9)(PEmpty)]
    |> firstOf
    |> step

let fromNested =
    PEmpty
    |> PAt(2)
    |> expand
    |> firstOf
    |> step

let noise = churn(1000)([]) + churn(1000)([])

renderAll(fromEmpty) + renderAll(fromPart) + renderAll(fromNested) + "|" + Ashes.Text.fromInt(noise) |> Ashes.IO.print

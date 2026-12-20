// expect: empty;at1(empty);|2000
type Pat =
    | PAt(Int, Pat)
    | PEmpty

let expand flag pattern =
    if flag
    then [PEmpty]
    else [pattern]

let firstOf patterns =
    match patterns with
        | [] -> PEmpty
        | p :: _ -> p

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

let fresh =
    [PAt(5)(PEmpty)]
    |> firstOf
    |> expand(true)

let kept =
    [PAt(1)(PEmpty), PAt(9)(PEmpty)]
    |> firstOf
    |> expand(false)

let noise = churn(1000)([]) + churn(1000)([])

renderAll(fresh) + renderAll(kept) + "|" + Ashes.Text.fromInt(noise) |> Ashes.IO.print

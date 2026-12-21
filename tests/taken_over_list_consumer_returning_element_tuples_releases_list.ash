// A loop hands each case's expansion to a consumer returning tuples of the expanded elements and an
// Int: two build a list literal at their return (one ignoring the accumulator), one accumulates
// the tuples in a loop of its own. Each result keeps its elements alive; they are read after 1,000
// further allocations.
// expect: v1:1,v2:1,<empty>:1,|v1:2,v2:2,<empty>:2,|w5:3,<empty>:3,|0
type Pat =
    | PAt(Int, Pat)
    | PEmpty
    | PVar(Str)

let expand pattern =
    match pattern with
        | PAt(_span, inner) -> [inner]
        | other -> [other]

let firstOf patterns acc =
    match patterns with
        | [] -> acc
        | pattern :: _rest -> (pattern, 1) :: acc

let onlyFirst patterns acc =
    match patterns with
        | [] -> acc
        | pattern :: _rest -> [(pattern, 3)]

let recursive pairUp patterns acc =
    match patterns with
        | [] -> acc
        | pattern :: rest -> pairUp(rest)((pattern, 2) :: acc)

let recursive loopFirst cases acc =
    match cases with
        | [] -> acc
        | p :: rest ->
            acc
            |> firstOf(expand(p))
            |> loopFirst(rest)

let recursive loopPairs cases acc =
    match cases with
        | [] -> acc
        | p :: rest ->
            acc
            |> pairUp(expand(p))
            |> loopPairs(rest)

let recursive loopOnly cases acc =
    match cases with
        | [] -> acc
        | (p, _b) :: rest ->
            acc
            |> onlyFirst(expand(p))
            |> loopOnly(rest)

let showPat pattern =
    match pattern with
        | PVar(name) -> name
        | PEmpty -> "<empty>"
        | PAt(_, _) -> "<at>"

let recursive render xs acc =
    match xs with
        | [] -> acc
        | (pattern, k) :: rest -> render(rest)(showPat(pattern) + ":" + Ashes.Text.fromInt(k) + "," + acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let cases (n: Int) = [PAt(n)(PVar("v" + Ashes.Text.fromInt(n))), PVar("v" + Ashes.Text.fromInt(n + 1)), PEmpty]

let a =
    loopFirst(cases(1))([])

let b =
    loopPairs(cases(1))([])

let c = loopOnly([(PAt(4)(PVar("w" + Ashes.Text.fromInt(4))), 1), (PVar("w" + Ashes.Text.fromInt(5)), 2)])([])

let d = loopOnly([(PEmpty, 3)])([])

let spent = noise(1000)(0)

Ashes.IO.print(render(a)("") + "|" + render(b)("") + "|" + render(c)("") + render(d)("") + "|" + Ashes.Text.fromInt(spent - spent))

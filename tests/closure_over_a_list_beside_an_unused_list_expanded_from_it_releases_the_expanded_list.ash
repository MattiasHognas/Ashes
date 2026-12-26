// expect: 2592 2592 600
// The closure is made over the list its function was given; the list expanded from it has the same
// type, stays in a slot of the function and is reached by no result.
type Pat =
    | PAt(Int, Pat)
    | PEmpty
    | PVar(Str)

let recursive expand pattern environment =
    match pattern with
        | PAt(_span, inner) -> expand(inner)(environment)
        | other -> [other]

let recursive expandedArms patterns body guard acc =
    match patterns with
        | [] -> acc
        | pattern :: rest -> expandedArms(rest)(body)(guard)((pattern, body, guard) :: acc)

let recursive expandCases cases environment acc =
    match cases with
        | [] -> Ashes.Collection.List.reverse(acc)
        | (pattern, body, guard) :: rest ->
            acc
            |> expandedArms(expand(pattern)(environment))(body)(guard)
            |> expandCases(rest)(environment)

let showPat pattern =
    match pattern with
        | PVar(name) -> name
        | PEmpty -> "<empty>"
        | PAt(_, _) -> "<at>"

let recursive render xs =
    match xs with
        | [] -> ""
        | (pattern, body, _) :: rest -> showPat(pattern) + Ashes.Text.fromInt(body) + "/" + render(rest)

let makeCases (n: Int) = [(PAt(n)(PVar("larch-" + Ashes.Text.fromInt(n))), 1, Some(n)), (PVar("rowan-" + Ashes.Text.fromInt(n)), 2, None), (PEmpty, 3, Some(0))]

let annotated (cases: List((Pat, Int, Maybe(Int)))) (environment: List(Str)) =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(cases))

let single cases =
    (let expanded = expandCases(cases)(["e"])([])
    in
        given (prefix) -> render(cases) + prefix)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let recursive callSum fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callSum(rest)(acc + Ashes.Text.byteLength(f("<")))

let recursive collectAnnotated (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> annotated
        in collectAnnotated(n - 1)(stage(["a"]) :: acc)

let recursive collectSingle (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> single
        in collectSingle(n - 1)(stage :: acc)

let first = collectAnnotated(100)([])

let second = collectSingle(100)([])

let churned = churn(600)([])

Ashes.IO.print(Ashes.Text.fromInt(callSum(first)(0)) + " " + Ashes.Text.fromInt(callSum(second)(0)) + " " + Ashes.Text.fromInt(churned))

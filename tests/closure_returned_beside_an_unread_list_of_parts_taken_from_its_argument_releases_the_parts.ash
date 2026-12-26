// expect: 671 742 651 1000
// A function expands the cases it is given into a list and returns a closure that reads the cases, not
// the list. The list took over the references to the parts it was built of; nothing the closure
// holds reaches them, so they are given back when the function returns. The second function reads
// the expanded list for its text only, the third returns a closure over another parameter as well.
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

let makeCases (n: Int) = [(PAt(n)(PVar("head-long-enough-" + Ashes.Text.fromInt(n))), 1, Some(n)), (PVar("v-long-enough-" + Ashes.Text.fromInt(n)), 2, None), (PEmpty, 3, Some(0))]

let rendererDirect cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(cases))

let rendererOfAll cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in render(cases))

let rendererNaming cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(cases) + Ashes.Text.join("-")(environment))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let recursive callSum fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callSum(rest)(acc + Ashes.Text.byteLength(f("<")))

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> rendererDirect
        in collect(n - 1)(stage(["a"]) :: acc)

let recursive collectNaming (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> rendererNaming
        in collectNaming(n - 1)(stage(["a", Ashes.Text.fromInt(n)]) :: acc)

let recursive textSum (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        textSum(n - 1)(acc + Ashes.Text.byteLength(rendererOfAll(makeCases(n))(["a"])))

let direct = collect(20)([])

let naming = collectNaming(20)([])

let churned = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(callSum(direct)(0)) + " " + Ashes.Text.fromInt(callSum(naming)(0)) + " " + Ashes.Text.fromInt(textSum(20)(0)) + " " + Ashes.Text.fromInt(churned))

// expect: used! 16676 1000
// The declining helper is used: called once, its result printed before the rest.
type Nest(a) =
    | L(a)
    | N(Nest(List(a)))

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

let renderer cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(expanded))

let rendererRev cases environment =
    (let expanded = Ashes.Collection.List.reverse(cases)
    in
        given (prefix) -> prefix + render(expanded))

let rendererDirect cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(expanded) + render(cases))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let recursive callAll fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + "|" + callAll(rest)

let recursive callSum fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callSum(rest)(acc + Ashes.Text.byteLength(f("<")))

let recursive collectStaged (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> renderer
        in collectStaged(n - 1)(stage(["a"]) :: stage(["b"]) :: acc)

let recursive collectDirect (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> rendererDirect
        in collectDirect(n - 1)(stage(["a"]) :: acc)

let recursive latest (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> rendererRev
        in latest(n - 1)([stage(["a"])])

let recursive shared cases (n: Int) acc =
    if n == 0
    then acc
    else shared(cases)(n - 1)(rendererDirect(cases)(["a"]) :: acc)

let direct = collectDirect(200)([])

let churned = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(callSum(direct)(0)) + " " + Ashes.Text.fromInt(churned))

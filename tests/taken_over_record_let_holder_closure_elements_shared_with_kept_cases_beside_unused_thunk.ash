// expect: a:head1/v1/<empty>|head1/v1/<empty>|b:head1/v1/<empty>|2000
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
        | (pattern, _, _) :: rest ->
            match rest with
                | [] -> showPat(pattern)
                | _ -> showPat(pattern) + "/" + render(rest)

let makeCases (n: Int) = [(PAt(n)(PVar("head" + Ashes.Text.fromInt(n))), 1, Some(n)), (PVar("v" + Ashes.Text.fromInt(n)), 2, None), (PEmpty, 3, Some(0))]

let renderer cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(expanded))

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let cases = makeCases(1)

let thunk f x =
    given (_u) -> f(x)

let show = renderer(cases)(["env"])

let first = show("a:")

let noise = churn(1000)([]) + churn(1000)([])

let expandedAgain = expandCases(cases)(["env"])([])

first + "|" + render(expandedAgain) + "|" + show("b:") + "|" + Ashes.Text.fromInt(noise) |> Ashes.IO.print

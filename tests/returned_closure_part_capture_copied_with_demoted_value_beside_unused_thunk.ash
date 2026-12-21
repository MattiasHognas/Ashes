// expect: a:head1/v1/<empty>@head1|b:head1/v1/<empty>@head1|2000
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

let firstPattern xs =
    match xs with
        | [] -> PEmpty
        | (pattern, _, _) :: _ -> pattern

let renderer cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        let first = firstPattern(expanded)
        in
            given (prefix) -> prefix + render(expanded) + "@" + showPat(first))

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let show =
    renderer(makeCases(1))(["env"])

let noise = churn(1000)([]) + churn(1000)([])

show("a:") + "|" + show("b:") + "|" + Ashes.Text.fromInt(noise) |> Ashes.IO.print

// expect: <head-long-enough-11?1/v-long-enough-12/<empty>3?0|>head-long-enough-10001?1000/v-long-enough-10002/<empty>3?0|1000|1000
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

let showGuard guard =
    match guard with
        | Some(g) -> "?" + Ashes.Text.fromInt(g)
        | None -> ""

let recursive render xs =
    match xs with
        | [] -> ""
        | (pattern, body, guard) :: rest ->
            match rest with
                | [] -> showPat(pattern) + Ashes.Text.fromInt(body) + showGuard(guard)
                | _ -> showPat(pattern) + Ashes.Text.fromInt(body) + showGuard(guard) + "/" + render(rest)

let makeCases (n: Int) = [(PAt(n)(PVar("head-long-enough-" + Ashes.Text.fromInt(n))), 1, Some(n)), (PVar("v-long-enough-" + Ashes.Text.fromInt(n)), 2, None), (PEmpty, 3, Some(0))]

let renderer cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        given (prefix) -> prefix + render(expanded))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive callAll fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + "|" + callAll(rest)

let thunk f x =
    given (_u) -> f(x)

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else
        collect(n - 1)(renderer(makeCases(n))(["env"]) :: acc)

let recursive lastOf fs =
    match fs with
        | [] -> "none"
        | f :: rest ->
            match rest with
                | [] -> f(">")
                | _ -> lastOf(rest)

let fs = collect(1000)([])

let churned = churn(1000)([])

let first =
    match fs with
        | [] -> "none"
        | f :: _ -> f("<")

Ashes.IO.print(first + "|" + lastOf(fs) + "|" + Ashes.Text.fromInt(Ashes.Collection.List.length(fs)) + "|" + Ashes.Text.fromInt(churned))

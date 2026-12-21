// expect: used! <head-long-enough-11?1/v-long-enough-12/<empty>3?0|~<head-long-enough-21?2/v-long-enough-22/<empty>3?0|~<head-long-enough-41?4/v-long-enough-42/<empty>3?0|<!| {head-long-enough-41?4/v-long-enough-42/<empty>3?0 1000
// The declining helper is used: called once, its result printed before the rest.
// As closures_over_let_list_built_from_an_int_returned_in_lists_and_applied_later, beside a used declining helper.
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

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive callAll fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + "|" + callAll(rest)

let recursive collectStaged (n: Int) acc =
    if n == 0
    then acc
    else
        let stage =
            n
            |> makeCases
            |> renderer
        in collectStaged(n - 1)(stage(["a"]) :: stage(["b"]) :: acc)

let one (n: Int) =
    (let cases = makeCases(n)
    in [renderer(cases)(["a"])])

let oneLet (n: Int) =
    (let cases = makeCases(n + 1)
    in
        let f = renderer(cases)(["c"])
        in
            [f, given (p) -> p + "!"])

let applyAll fs =
    Ashes.Collection.List.map(given (f) -> f("{"))(fs)

let kept = [one(1), one(2), oneLet(3)]

let applied =
    4
    |> one
    |> applyAll

let churned = churn(1000)([])

let shownKept = Ashes.Collection.List.map(callAll)(kept)

Ashes.IO.print(Ashes.Text.join("~")(shownKept) + " " + Ashes.Text.join(",")(applied) + " " + Ashes.Text.fromInt(churned))

// expect: used! <head-long-enough-11?1/v-long-enough-12/<empty>3?0|<35L17|~<35:<at>1?2/v-long-enough-22/<empty>3?0|~<head-long-enough-31?3/v-long-enough-32/<empty>3?0|<35L17| 1000
// The declining helper is used: called once, its result printed before the rest.
// As closures_capturing_scalars_computed_from_a_let_list_applied_after_it_is_released, beside a used declining helper.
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

let counted (n: Int) =
    (let cases = makeCases(n)
    in
        let f = renderer(cases)(["c"])
        in
            let total =
                cases
                |> render
                |> Ashes.Text.length
            in
                let half = total / 2
                in
                    let long = total > 30
                    in
                        [f, given (p) ->
                            p + Ashes.Text.fromInt(total) + (if long
                            then "L"
                            else "S") + Ashes.Text.fromInt(half)])

let alsoList (n: Int) =
    (let cases = makeCases(n)
    in
        let total =
            cases
            |> render
            |> Ashes.Text.length
        in
            [given (p) -> p + Ashes.Text.fromInt(total) + ":" + render(cases)])

let kept = [counted(1), alsoList(2), counted(3)]

let churned = churn(1000)([])

Ashes.IO.print(Ashes.Text.join("~")(Ashes.Collection.List.map(callAll)(kept)) + " " + Ashes.Text.fromInt(churned))

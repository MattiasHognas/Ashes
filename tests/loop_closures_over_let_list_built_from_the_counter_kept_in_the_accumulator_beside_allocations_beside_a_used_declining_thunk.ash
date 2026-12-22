// expect: used! <head-long-enough-11?1/v-long-enough-12/<empty>3?0 748150 26484 [head-long-enough-11?1/v-long-enough-12/<empty>3?011484 1000
// The declining helper is used: called once, its result printed before the rest.
// As loop_closures_over_let_list_built_from_the_counter_kept_in_the_accumulator_beside_allocations, beside a used declining helper.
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

let recursive collect (n: Int) acc (total: Int) =
    if n == 0
    then (acc, total)
    else
        let cases = makeCases(n)
        in
            let junk = churn(50)([])
            in
                collect(n - 1)(renderer(cases)(["env"]) :: acc)(total + junk + Ashes.Text.length(render(cases)))

let recursive keepLast (n: Int) last (total: Int) =
    if n == 0
    then
        (match last with
            | Some(f) -> f("[")
            | None -> "") + Ashes.Text.fromInt(total)
    else
        let cases = makeCases(n)
        in
            keepLast(n - 1)(["env"]
            |> renderer(cases)
            |> Some)(total + Ashes.Text.length(render(cases)))

let result = collect(300)([])(0)

let last = keepLast(300)(None)(0)

let churned = churn(1000)([])

let recursive hashAll fs (h: Int) =
    match fs with
        | [] -> h
        | f :: rest ->
            hashAll(rest)((h * 31 + Ashes.Text.length(f("<"))) % 1000003)

match result with
    | (fs, total) ->
        match fs with
            | f :: _ ->
                Ashes.IO.print(f("<") + " " + Ashes.Text.fromInt(hashAll(fs)(7)) + " " + Ashes.Text.fromInt(total) + " " + last + " " + Ashes.Text.fromInt(churned))
            | [] -> Ashes.IO.print("empty")

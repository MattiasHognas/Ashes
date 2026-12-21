// A callee whose result holds nothing of the list it borrows (a closure capturing nothing in Some, a
// count built fresh, a record of new values) leaves the caller's let owner of that list released;
// the results are read after 1,000 further allocations.
// expect: :guarded|n=2|tag2/7|0
type Pattern =
    | PVar(Str)
    | PCons(Pattern, Pattern)

type Summary =
    | label: Str
    | total: Int

let thunk f x =
    given (_u) -> f(x)

let show error =
    match error with
        | Some(render) -> render(Unit)
        | None -> "none"

let recursive firstGuarded (cases: List((Pattern, Maybe(Int)))) =
    match cases with
        | [] -> None
        | (_pattern, guard) :: rest ->
            match guard with
                | Some(_g) ->
                    Some(given (u: Unit) -> ":guarded")
                | None -> firstGuarded(rest)

let recursive countFrom (cases: List((Pattern, Maybe(Int)))) (acc: Int) =
    match cases with
        | [] -> acc
        | _ :: rest -> countFrom(rest)(acc + 1)

let counted (cases: List((Pattern, Maybe(Int)))) =
    "n=" + Ashes.Text.fromInt(countFrom(cases)(0))

let summarize (cases: List((Pattern, Maybe(Int)))) =
    match cases with
        | [] -> Summary(label = "none", total = 0)
        | (_p, _g) :: _rest ->
            Summary(label = "tag" + Ashes.Text.fromInt(countFrom(cases)(0)), total = 7)

let makeCases (n: Int) = [(PVar("e"), None), (PCons(PVar("a" + Ashes.Text.fromInt(n)))(PVar("rest")), Some(n))]

let coverageError (n: Int) =
    (let expanded = makeCases(n)
    in
        match firstGuarded(expanded) with
            | Some(render) -> Some(render)
            | None -> None)

let countOf (n: Int) =
    (let expanded = makeCases(n)
    in counted(expanded))

let summaryOf (n: Int) =
    (let expanded = makeCases(n)
    in summarize(expanded))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let r = coverageError(4)

let c = countOf(5)

let s = summaryOf(6)

let spent = noise(1000)(0)

Ashes.IO.print(show(r) + "|" + c + "|" + s.label + "/" + Ashes.Text.fromInt(s.total) + "|" + Ashes.Text.fromInt(spent - spent))

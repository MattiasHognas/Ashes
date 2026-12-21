// A callee returns Some(closure) over a pattern part of the list it borrows; the caller's let owner of
// that list is never released: 13 cells stay live at exit (a leak, open), also with a closure
// capturing nothing. The closure is called after 1,000 further allocations.
// expect: a4::rest:guarded0
let thunk f x =
    given (_u) -> f(x)

type Pattern =
    | PVar(Str)
    | PCons(Pattern, Pattern)

let recursive describe (pattern: Pattern) =
    match pattern with
        | PVar(name) -> name
        | PCons(head, tail) -> describe(head) + "::" + describe(tail)

let show error =
    match error with
        | Some(render) -> render(Unit)
        | None -> "none"

let recursive firstGuarded (cases: List((Pattern, Maybe(Int)))) =
    match cases with
        | [] -> None
        | (pattern, guard) :: rest ->
            match guard with
                | Some(_g) ->
                    Some(given (u: Unit) -> describe(pattern) + ":guarded")
                | None -> firstGuarded(rest)

let makeCases (n: Int) = [(PVar("e"), None), (PCons(PVar("a" + Ashes.Text.fromInt(n)))(PVar("rest")), Some(n))]

let coverageError (n: Int) =
    (let expanded = makeCases(n)
    in
        match firstGuarded(expanded) with
            | Some(render) -> Some(render)
            | None -> None)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let r = coverageError(4)

let spent = noise(1000)(0)

Ashes.IO.print(show(r) + Ashes.Text.fromInt(spent - spent))

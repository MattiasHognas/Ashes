// A function returns a foreign handle beside a closure that reads a fresh list the handle was made
// from, with an unused declining helper in the program; the list stays alive for the closure, read
// after many further allocations.
// expect: 1000 6
external type Cell
external calloc(Int, Int) -> Cell
external findIn(FfiBuffer(Cell), Int, Int) -> Cell = "memchr"

let recursive cells c n =
    if n == 0
    then []
    else c :: cells(c)(n - 1)

let recursive words n =
    if n == 0
    then []
    else "w" + Ashes.Text.fromInt(n) :: words(n - 1)

let make c =
    (let xs = cells(c)(3)
    in
        let ws = words(3)
        in
            (findIn(xs)(0)(8), given (k) -> k + Ashes.Collection.List.length(ws) + Ashes.Collection.List.length(xs)))

let thunk f x =
    given (_u) -> f(x)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Text.length("x" + Ashes.Text.fromInt(n)) - Ashes.Text.length(Ashes.Text.fromInt(n)))

match 1
|> calloc(1)
|> make with
    | (_, f) ->
        let total = churn(1000)(0)
        in
            Ashes.IO.print(Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(f(0)))

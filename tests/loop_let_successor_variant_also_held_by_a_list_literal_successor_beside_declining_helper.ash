// expect: empty/ a1/ a2/ b3/b6, 1000 used!
// A let-bound variant is handed to the back edge by name and inside a list literal, a cons, or not at all; the list's copy borrows the cell's child, so the copy of the named successor does not release it. 0, 1, 2 and 100,000 iterations, results read after 1,000 further allocations. Beside a used declining helper.
type Box(a) =
    | Empty
    | Full(a)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show b =
    match b with
        | Empty -> "empty"
        | Full(s) -> s

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive loop n seen last =
    if n == 0
    then (last, seen)
    else
        let next =
            match last with
                | Empty -> Full("a" + Ashes.Text.fromInt(n))
                | Full(s) ->
                    if n % 3 == 0
                    then Full("b" + Ashes.Text.fromInt(n))
                    else Full(s)
        in
            if n % 5 == 0
            then loop(n - 1)([next])(next)
            else
                if n % 7 == 0
                then loop(n - 1)(next :: seen)(last)
                else loop(n - 1)(seen)(next)

let showAll xs =
    Ashes.Collection.List.foldLeft(given (acc) ->
        given (b) -> acc + show(b) + ",")("")(xs)

let out k =
    match loop(k)([])(Empty) with
        | (b, seen) -> show(b) + "/" + showAll(seen)

let r0 = out(0)

let r1 = out(1)

let r2 = out(2)

let r3 = out(100000)

let junk = churn(1000)([])

Ashes.IO.print(r0 + " " + r1 + " " + r2 + " " + r3 + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + usedThunk(0))

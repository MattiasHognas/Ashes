// expect: empty a1 a2 b3 seed7 seed8 1000 used!
// A let-bound variant rebuilt out of an earlier let-bound variant only borrows the child it matched out of that cell; the back edge's copy of it takes a reference of its own and releases nothing the cell did not own. 0, 1, 2 and 100,000 iterations and seeded starts, results read after 1,000 further allocations. Beside a used declining helper.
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

let recursive loop n last =
    if n == 0
    then last
    else
        let next =
            match last with
                | Empty -> Full("a" + Ashes.Text.fromInt(n))
                | Full(s) ->
                    if n % 3 == 0
                    then Full("b" + Ashes.Text.fromInt(n))
                    else Full(s)
        in
            let again =
                match next with
                    | Empty -> Empty
                    | Full(s) ->
                        if n % 4 == 0
                        then Full(s + "+")
                        else Full(s)
            in
                if n == 1
                then again
                else loop(n - 1)(again)

let r0 = loop(0)(Empty)

let r1 = loop(1)(Empty)

let r2 = loop(2)(Empty)

let r3 = loop(100000)(Empty)

let r4 = loop(1)(Full("seed" + Ashes.Text.fromInt(7)))

let r5 = loop(2)(Full("seed" + Ashes.Text.fromInt(8)))

let junk = churn(1000)([])

Ashes.IO.print(show(r0) + " " + show(r1) + " " + show(r2) + " " + show(r3) + " " + show(r4) + " " + show(r5) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + usedThunk(0))

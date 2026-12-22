// expect: b1 b1 1005
// A loop successor bound by a let rewraps a child of the loop parameter in one arm and builds a fresh one in another; the result is read after 1,000 further allocations. Beside a used declining helper.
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
                    if n % 2 == 0
                    then Full(s)
                    else Full("b" + Ashes.Text.fromInt(n))
        in loop(n - 1)(next)

let seed = (Full("seed" + Ashes.Text.fromInt(1)), 3)

let r =
    match seed with
        | (b, k) -> loop(k * 2)(b)

let q =
    match seed with
        | (b, k) -> loop(k * 0 + 2)(b)

let junk = churn(1000)([])

Ashes.IO.print(show(r) + " " + show(q) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) + Ashes.Text.length(usedThunk(0))))

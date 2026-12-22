// expect: b190 seed11 b2199 1005
// A let-bound loop successor holding an arena tuple, which keeps a child of the loop parameter in one arm and a fresh string in another; results read after 1,000 further allocations. Beside a used declining helper.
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
        | Full((s, k)) -> s + Ashes.Text.fromInt(k)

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
                | Empty -> Full(("a" + Ashes.Text.fromInt(n), n))
                | Full((s, k)) ->
                    if k % 2 == 0
                    then Full((s, k + 1))
                    else Full(("b" + Ashes.Text.fromInt(n), k + 1))
        in loop(n - 1)(next)

let seed = (Full(("seed" + Ashes.Text.fromInt(1), 0)), 3)

let r =
    match seed with
        | (b, k) -> loop(k * 30)(b)

let q =
    match seed with
        | (b, k) -> loop(k - 2)(b)

let junk = churn(1000)([])

Ashes.IO.print(show(r) + " " + show(q) + " " + show(loop(100)(Empty)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) + Ashes.Text.length(usedThunk(0))))

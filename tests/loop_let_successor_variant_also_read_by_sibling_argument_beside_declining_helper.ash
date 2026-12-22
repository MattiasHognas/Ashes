// expect: b1 1297
// A loop successor bound by a let, rewrapping a child of the loop parameter, is also read by a sibling argument of the same self call. Beside a used declining helper.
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

let size b =
    match b with
        | Empty -> 0
        | Full(s) -> Ashes.Text.length(s)

let recursive loop n last total =
    if n == 0
    then (last, total)
    else
        let next =
            match last with
                | Empty -> Full("a" + Ashes.Text.fromInt(n))
                | Full(s) ->
                    if n % 2 == 0
                    then Full(s)
                    else Full("b" + Ashes.Text.fromInt(n))
        in loop(n - 1)(next)(total + size(next))

let junk = churn(1000)([])

Ashes.IO.print(
    match loop(100)(Empty)(0) with
        | (b, t) ->
            show(b) + " " + Ashes.Text.fromInt(t + Ashes.Collection.List.length(junk) + Ashes.Text.length(usedThunk(0)))
)

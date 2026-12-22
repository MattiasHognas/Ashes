// expect: b3 1005
// A let-bound variant rewrapping a child of the loop parameter is the successor on one path and the loop result on another; the result is read after 1,000 further allocations. Beside a used declining helper.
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
            if n == 1
            then next
            else loop(n - 1)(next)

let r = loop(100)(Empty)

let junk = churn(1000)([])

Ashes.IO.print(show(r) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) + Ashes.Text.length(usedThunk(0))))

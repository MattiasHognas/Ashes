// expect: used! 1?31?- 1000 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop builds, on every iteration, a closure over a let-bound lambda literal, applies it, and
// passes it to the next iteration, threading a growing list of the results.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let tagOf (xs: List(Str)) (m: Str) =
    match xs with
        | h :: _ -> h + m
        | [] -> "none"

let keep (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h =
            given (y) -> tag + y
        in
            let mk (k: Int) =
                given (x) ->
                    h(Ashes.Text.fromInt(x + k)) + h("-")
            in mk(2))

let recursive go (i: Int) (acc: List(Str)) (f: Int -> Str) =
    if i == 0
    then
        f(1) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(acc))
    else
        let g = keep([Ashes.Text.fromInt(i)])
        in go(i - 1)(g(i) :: acc)(g)

let n1 = churn(1000)([])

Ashes.IO.print(go(1000)([])(given (x) -> "start") + " " + Ashes.Text.fromInt(n1))

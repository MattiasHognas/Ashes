// expect: used! a1?32a1?3|b2!4234|a1?72a1?3b2!8234|2000
// The declining helper is used: called once, its result printed before the rest.
// Chains of three and four let-bound lambda literals, each capturing the one before, captured by
// a returned closure. Called after the function returned and after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let tagOf (xs: List(Str)) (m: Str) =
    match xs with
        | h :: _ -> h + m
        | [] -> "none"

let keep3 (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y) -> tag + y
        in
            let h2 =
                given (y) -> h1(y) + "2"
            in
                let h3 =
                    given (y) -> h2(y) + h1("3")
                in
                    let mk (k: Int) =
                        given (x) ->
                            x + k
                            |> Ashes.Text.fromInt
                            |> h3
                    in mk(2))

let keep4 (xs: List(Str)) =
    (let tag = tagOf(xs)("!")
    in
        let h1 =
            given (y) -> tag + y
        in
            let h2 =
                given (y) -> h1(y) + "2"
            in
                let h3 =
                    given (y) -> h2(y) + "3"
                in
                    let h4 =
                        given (y) -> h3(y) + "4"
                    in
                        let mk (k: Int) =
                            given (x) ->
                                x + k
                                |> Ashes.Text.fromInt
                                |> h4
                        in mk(2))

let f1 = keep3(["a" + Ashes.Text.fromInt(1)])

let f2 = keep4(["b" + Ashes.Text.fromInt(2)])

let n1 = churn(1000)([])

let r1 = f1(1) + "|" + f2(2)

let n2 = churn(1000)([])

Ashes.IO.print(r1 + "|" + f1(5) + f2(6) + "|" + Ashes.Text.fromInt(n1 + n2))

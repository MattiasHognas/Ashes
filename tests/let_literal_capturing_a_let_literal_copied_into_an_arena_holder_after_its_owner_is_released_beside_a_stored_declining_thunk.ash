// expect: used! a1?3a1?+a1?-!|b2?4b2?+b2?-!|a1?5a1?+a1?-!|2000
// The declining helper is used: called once, its result printed before the rest.
// As let_literal_closure_copied_into_an_arena_holder_after_its_owner_is_released, with a second
// let-bound lambda literal that captures the first: the returned closure captures both, the
// second through the first.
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

let keep (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y) -> tag + y
        in
            let h2 =
                given (y) -> h1(y) + h1("+")
            in
                let mk (k: Int) =
                    given (x) ->
                        h2(Ashes.Text.fromInt(x + k)) + h1("-")
                in mk(2))

let wrap (xs: List(Str)) =
    (let f = keep(xs)
    in
        given (u: Int) -> f(u) + "!")

let w1 = wrap(["a" + Ashes.Text.fromInt(1)])

let n1 = churn(1000)([])

let w2 = wrap(["b" + Ashes.Text.fromInt(2), "z"])

let n2 = churn(1000)([])

Ashes.IO.print(w1(1) + "|" + w2(2) + "|" + w1(3) + "|" + Ashes.Text.fromInt(n1 + n2))

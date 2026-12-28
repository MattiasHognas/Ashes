// expect: used! a1?3a1?-!|b2?4b2?-!|a1?5a1?-!|2000
// The declining helper is used: called once, its result printed before the rest.
// A closure over a let-bound lambda literal (`h`, over a string the function computes) is
// returned and copied to the counted heap; a caller's closure captures it and is itself returned,
// so beside a used declining helper it stays in the arena and holds an arena copy of the counted
// closure running the twin of its label, whose own capture is the twin of `h`. Each closure is
// called after its owner's scope ended and after 1,000 further allocations.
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

let wrap (xs: List(Str)) =
    (let f = keep(xs)
    in
        given (u: Int) -> f(u) + "!")

let w1 = wrap(["a" + Ashes.Text.fromInt(1)])

let n1 = churn(1000)([])

let w2 = wrap(["b" + Ashes.Text.fromInt(2), "z"])

let n2 = churn(1000)([])

Ashes.IO.print(w1(1) + "|" + w2(2) + "|" + w1(3) + "|" + Ashes.Text.fromInt(n1 + n2))

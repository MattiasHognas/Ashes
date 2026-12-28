// expect: used! a1?3|4b2?v|a1?78b2?v|2000
// The declining helper is used: called once, its result printed before the rest.
// A closure captures a let bound to a match whose arms are a lambda literal and a closure over a
// value of a type variable, reached by the result only through a local stage. Called after the
// function returned and after 1,000 further allocations.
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

let keep v (sel: Int) (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h =
            match sel with
                | 0 ->
                    given (y: Str) -> tag + y
                | _ ->
                    given (y: Str) ->
                        match (v, y) with
                            | (_, s) -> s + tag + "v"
        in
            let mk (k: Int) =
                given (x) ->
                    x + k
                    |> Ashes.Text.fromInt
                    |> h
            in mk(2))

let f1 = keep(1)(0)(["a" + Ashes.Text.fromInt(1)])

let f2 = keep("w" + Ashes.Text.fromInt(0))(1)(["b" + Ashes.Text.fromInt(2)])

let n1 = churn(1000)([])

let r1 = f1(1) + "|" + f2(2)

let n2 = churn(1000)([])

Ashes.IO.print(r1 + "|" + f1(5) + f2(6) + "|" + Ashes.Text.fromInt(n1 + n2))

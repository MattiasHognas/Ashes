// expect: used! 3a1?v+a1?v|4b2?v+b2?v|c3?5c3?+|td4?d4?td4?d4?|7a1?v+a1?v8b2?v+b2?vc3?9c3?+td4?d4?td4?d4?|2000
// The declining helper is used: called once, its result printed before the rest.
// A let-bound lambda literal captures another let-bound lambda literal that captures a value of a
// type variable, or a let shadowing a literal with an `if`: neither has a complete counted copy,
// so a returned closure capturing the second is not copied by its label. Called after the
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

let keepV v (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y: Str) ->
                match (v, y) with
                    | (_, s) -> s + tag + "v"
        in
            let h2 =
                given (y) -> h1(y) + h1("+")
            in
                let mk (k: Int) =
                    given (x) ->
                        x + k
                        |> Ashes.Text.fromInt
                        |> h2
                in mk(2))

let keepS (flag: Bool) (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h1 =
            given (y) -> tag + y
        in
            let h1 =
                if flag
                then h1
                else
                    thunk(given (s: Str) -> s + tag)("t" + tag)
            in
                let h2 =
                    given (y) -> h1(y) + h1("+")
                in
                    let mk (k: Int) =
                        given (x) ->
                            x + k
                            |> Ashes.Text.fromInt
                            |> h2
                    in mk(2))

let f1 = keepV(1)(["a" + Ashes.Text.fromInt(1)])

let f2 = keepV("w" + Ashes.Text.fromInt(0))(["b" + Ashes.Text.fromInt(2)])

let f3 = keepS(true)(["c" + Ashes.Text.fromInt(3)])

let f4 = keepS(false)(["d" + Ashes.Text.fromInt(4)])

let n1 = churn(1000)([])

let r1 = f1(1) + "|" + f2(2) + "|" + f3(3) + "|" + f4(4)

let n2 = churn(1000)([])

Ashes.IO.print(r1 + "|" + f1(5) + f2(6) + f3(7) + f4(8) + "|" + Ashes.Text.fromInt(n1 + n2))

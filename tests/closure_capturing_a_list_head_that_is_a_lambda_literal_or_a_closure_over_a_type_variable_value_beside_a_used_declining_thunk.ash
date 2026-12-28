// expect: used! a1?3|4b2?v|a1?78b2?v|2000
// The declining helper is used: called once, its result printed before the rest.
// A closure captures the head of a list holding a let-bound lambda literal and a closure over a
// value of a type variable, in either order: the capture is not taken for the literal's.
// Called after the function returned and after 1,000 further allocations.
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

let keep v (flag: Bool) (xs: List(Str)) =
    (let tag = tagOf(xs)("?")
    in
        let h =
            given (y) -> tag + y
        in
            let alt =
                given (y: Str) ->
                    match (v, y) with
                        | (_, s) -> s + tag + "v"
            in
                let hs =
                    if flag
                    then [h, alt]
                    else [alt, h]
                in
                    let g =
                        match hs with
                            | a :: _ -> a
                            | [] -> h
                    in
                        let mk (k: Int) =
                            given (x) ->
                                x + k
                                |> Ashes.Text.fromInt
                                |> g
                        in mk(2))

let f1 = keep(1)(true)(["a" + Ashes.Text.fromInt(1)])

let f2 = keep("w" + Ashes.Text.fromInt(0))(false)(["b" + Ashes.Text.fromInt(2)])

let n1 = churn(1000)([])

let r1 = f1(1) + "|" + f2(2)

let n2 = churn(1000)([])

Ashes.IO.print(r1 + "|" + f1(5) + f2(6) + "|" + Ashes.Text.fromInt(n1 + n2))

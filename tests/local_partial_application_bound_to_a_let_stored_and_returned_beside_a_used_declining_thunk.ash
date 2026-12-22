// expect: used! 1021ab7#3|1006ab7#|1021x1#3|1000
// The declining helper is used: called once, its result printed before the rest.
// As local_partial_application_bound_to_a_let_stored_and_returned, beside a used declining helper.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let pack (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(1)
            in (f, 3))

let bare (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(6)
            in f)

let show (p: (Int -> (Int, Str), Int)) (spent: Int) =
    match p with
        | (f, n) ->
            match f(20 + spent) with
                | (v, t) -> Ashes.Text.fromInt(v) + t + Ashes.Text.fromInt(n)

let packed = pack(["ab" + Ashes.Text.fromInt(7), "cd"])

let alone = bare(["ab" + Ashes.Text.fromInt(7)])

let count = churn(1000)([])

let fromAlone =
    match alone(count) with
        | (v, t) -> Ashes.Text.fromInt(v) + t

Ashes.IO.print(show(packed)(count) + "|" + fromAlone + "|" + show(pack(["x" + Ashes.Text.fromInt(1)]))(count) + "|" + Ashes.Text.fromInt(count))

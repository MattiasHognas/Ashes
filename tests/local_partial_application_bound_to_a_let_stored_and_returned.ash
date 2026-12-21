// expect: 1021ab7#3|1006ab7#|1021x1#3|1000
// A local partial application bound to a let is returned inside a tuple and, from a second
// function, as the whole result: the closure the caller receives still holds its capture after
// the source list and the function's scope are released; applied after 1,000 further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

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

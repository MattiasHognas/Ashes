// A loop hands on a text a `let` concatenates, and beside it a closure a call built over the same
// text: `carried(n - 1)(s)(mk(s))`, the closure also inside `Some` and returned in a pair. The text
// is placed on the counted heap for the parameter after `mk(s)` was lowered, and that call was then
// given a reference nobody released: a text a round. Each loop runs 0, 1, 2 and 100,000 rounds, and
// every result is read after 1,000 further allocations.
// expect: ba,-a,-a,ba0|1s11s1,1s11s1,1s11s1,1s11s10|1s11s1,1s11s1,1s11s12s2,1s11s10|1s11s1,1s11s1,1s11s12s2,1s11s10|2789
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let mk (t: Str) =
    given (u: Unit) -> t

let tag (n: Int) = Ashes.Text.fromInt(n % 10)

let recursive noise (i: Int) (acc: List(Str)) =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive bare (n: Int) (t: Str) (f: Unit -> Str) =
    if n <= 0
    then (f, t)
    else
        let s = tag(n) + str(n)
        in
            s
            |> mk
            |> bare(n - 1)(s)

let recursive inSome (n: Int) (t: Str) (f: Maybe(Unit -> Str)) =
    if n <= 0
    then (f, t)
    else
        let s = tag(n) + str(n)
        in
            s
            |> mk
            |> Some
            |> inSome(n - 1)(s)

let recursive carried (n: Int) (t: Str) (ts: List(Str)) (f: Maybe(Unit -> Str)) =
    if n <= 0
    then (f, t, ts)
    else
        let s = tag(n) + str(n)
        in
            let ss = s :: []
            in
                if n % 2 == 0
                then
                    s
                    |> mk
                    |> Some
                    |> carried(n - 1)(s)(ss)
                else
                    s
                    |> mk
                    |> Some
                    |> carried(n - 1)(s)(ts)

let recursive toText (n: Int) (t: Str) (f: Unit -> Str) =
    if n <= 0
    then f(Unit) + t
    else
        let s = tag(n) + str(n)
        in
            s
            |> mk
            |> toText(n - 1)(s)

let show (f: Maybe(Unit -> Str)) =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let once (n: Int) =
    (let a =
        "b"
        |> mk
        |> bare(n)("a")
    in
        let b = inSome(n)("a")(None)
        in
            let c = carried(n)("a")([])(None)
            in
                let d =
                    "b"
                    |> mk
                    |> toText(n)("a")
                in
                    let count = noise(1000)([])
                    in
                        match (a, b, c) with
                            | ((f, t), (g, u), (h, v, vs)) -> f(Unit) + t + "," + show(g) + u + "," + show(h) + v + names(vs)("") + "," + d + Ashes.Text.fromInt(count - 1000))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.length(once(i % 7)))

Ashes.IO.print(once(0) + "|" + once(1) + "|" + once(2) + "|" + once(100000) + "|" + Ashes.Text.fromInt(rounds(100)(0)))

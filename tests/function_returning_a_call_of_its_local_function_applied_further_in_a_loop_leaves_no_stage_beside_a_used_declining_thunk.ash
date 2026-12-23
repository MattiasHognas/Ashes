// expect: used! 6pq5#3p 7pq5#3p 13ab#z4 14ab#z4 6pq5#3p | 1000 0,7,14,70000 7000 1000
// A function returns a call of its local function, which gives an arena closure, and is applied
// past it. The function asked its local function for a closure to take over although that one
// never hands one over, and so gave back a counted copy the caller applied further and released
// nowhere. The stage is applied at once, bound by a let and applied twice, and returned by a local
// function that builds a string of its own, in loops of zero, one, two and many iterations, with
// the final closures kept in a list by a loop and called after a thousand further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let owning (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) =
            let own = "z" + Ashes.Text.fromInt(k)
            in
                given (x) -> Ashes.Text.fromInt(x + k) + tag + own
        in mk(4))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(pair(["pq" + Ashes.Text.fromInt(i % 10)])(2)(i % 7)))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(pair(["pq" + Ashes.Text.fromInt(i % 10)])(2)(i % 7) :: acc)

let recursive keepStages (i: Int) acc =
    if i <= 0
    then acc
    else keepStages(i - 1)(pair(["pq" + Ashes.Text.fromInt(i % 10)])(2) :: acc)

let recursive callAll fs (i: Int) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callAll(rest)(i + 1)(acc + Ashes.Text.byteLength(f(i % 7)))

let stage = pair(["pq" + Ashes.Text.fromInt(5)])

let first = stage(2)

let second = stage(2)

let o = owning(["ab"])

let many = keepStages(1000)([])

let texts = keep(1000)([])

let count = churn(1000)([])

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(usedThunk(0) + " " + first(3) + " " + second(4) + " " + o(9) + " " + o(10) + " " + first(3) + " | " + Ashes.Text.fromInt(count) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + Ashes.Text.fromInt(callAll(many)(0)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(texts)))

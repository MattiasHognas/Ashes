// expect: <12 <12-12 <12 <12 <1219 <12<12
// A pair of a fresh closure is bound by a `let` and handed to the loop's next round, beside a stored
// thunk that keeps every function type out of counted data. The let releases its own reference; the
// one taken for the next round is released once no later round can reach the pair: when it is written
// inside another pair, when a round hands its old pair on instead, when the loop answers the closure
// or the pair itself, and when two positions trade their pairs.
let thunk f x =
    given (_u) -> f(x)

let stored =
    [thunk(given (s: Str) -> s + "!")("used")]

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Str) -> u + Ashes.Text.join("")(xs))

let recursive direct (i: Int) (n: Int) (p: (Str -> Str, Int)) =
    if i == n
    then
        match p with
            | (g, _) -> g("<")
    else
        let next = mk(2)
        in
            let t = (next, i)
            in direct(i + 1)(n)(t)

let recursive nested (i: Int) (n: Int) (p: ((Str -> Str, Int), Str -> Str)) =
    if i == n
    then
        match p with
            | ((g, _), h) -> g("<") + h("-")
    else
        let next = mk(2)
        in
            let t = ((next, i), next)
            in nested(i + 1)(n)(t)

let recursive kept (i: Int) (n: Int) (p: (Str -> Str, Int)) =
    if i == n
    then
        match p with
            | (g, _) -> g("<")
    else
        let next = mk(2)
        in
            let t = (next, i)
            in
                if i % 3 == 0
                then kept(i + 1)(n)(p)
                else kept(i + 1)(n)(t)

let recursive answer (i: Int) (n: Int) (p: (Str -> Str, Int)) =
    if i == n
    then
        match p with
            | (g, _) -> g
    else
        let next = mk(2)
        in
            let t = (next, i)
            in answer(i + 1)(n)(t)

let recursive whole (i: Int) (n: Int) (p: (Str -> Str, Int)) =
    if i == n
    then p
    else
        let next = mk(2)
        in
            let t = (next, i)
            in whole(i + 1)(n)(t)

let recursive traded (i: Int) (n: Int) (p: (Str -> Str, Int)) (q: (Str -> Str, Int)) =
    if i == n
    then
        match p with
            | (g, _) ->
                match q with
                    | (h, _) -> g("<") + h("<")
    else
        let next = mk(2)
        in
            let t = (next, i)
            in traded(i + 1)(n)(q)(t)

let last =
    match whole(0)(20)((mk(1), 0)) with
        | (g, k) -> g("<") + Ashes.Text.fromInt(k)

[direct(0)(20)((mk(1), 0)), nested(0)(20)(((mk(1), 0), mk(1))), kept(0)(21)((mk(1), 0)), answer(0)(20)((mk(1), 0))("<"), last, traded(0)(20)((mk(1), 0))((mk(1), 0))]
|> Ashes.Text.join(" ")
|> Ashes.IO.print

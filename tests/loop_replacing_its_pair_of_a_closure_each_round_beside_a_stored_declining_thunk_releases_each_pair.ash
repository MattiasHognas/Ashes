// expect: <12 <12+ <12<12 <1219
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

let recursive pair (i: Int) (p: (Str -> Str, Int)) =
    if i <= 0
    then
        match p with
            | (g, _) -> g("<")
    else
        let next = mk(2)
        in pair(i - 1)((next, i))

let recursive nested (i: Int) (p: ((Str -> Str, Int), Int)) (w: Str -> Str) =
    if i <= 0
    then w("<")
    else
        let next = mk(2)
        in
            match p with
                | ((g, _), _) ->
                    nested(i - 1)(((next, i), i))(given (u) -> g(u) + "+")

let recursive shifted (i: Int) (p: ((Str -> Str, Int), Str -> Str)) (w: Str -> Str) =
    if i <= 0
    then w("<")
    else
        let next = mk(2)
        in
            match p with
                | ((f, _), g) ->
                    shifted(i - 1)(((next, i), f))(given (u) -> g(u) + f(u))

let recursive answered (i: Int) (n: Int) (p: (Str -> Str, Int)) =
    if i == n
    then p
    else
        let next = mk(2)
        in answered(i + 1)(n)((next, i))

let last =
    match answered(0)(20)((mk(1), 0)) with
        | (g, k) -> g("<") + Ashes.Text.fromInt(k)

Ashes.IO.print(pair(20)((mk(1), 0)) + " " + nested(20)(((mk(2), 0), 0))(mk(3)) + " " + shifted(20)(((mk(1), 0), mk(2)))(mk(3)) + " " + last)

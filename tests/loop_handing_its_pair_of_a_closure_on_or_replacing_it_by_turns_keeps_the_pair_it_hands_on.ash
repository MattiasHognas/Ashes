// expect: <12 <123>12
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

let recursive one (i: Int) (n: Int) (p: (Str -> Str, Int)) =
    if i == n
    then
        match p with
            | (g, _) -> g("<")
    else
        let next = mk(2)
        in
            one(i + 1)(n)(if i % 2 == 0
            then (next, i)
            else p)

let recursive two (i: Int) (n: Int) (p: (Str -> Str, Int)) (q: (Str -> Str, Int)) =
    if i == n
    then
        match (p, q) with
            | ((g, _), (h, _)) -> g("<") + h(">")
    else
        let next = mk(i % 4)
        in
            two(i + 1)(n)(if i % 5 == 0
            then (next, i)
            else p)(if i % 3 == 0
            then p
            else q)

Ashes.IO.print(one(0)(20)((mk(1), 0)) + " " + two(0)(18)((mk(1), 0))((mk(2), 0)))

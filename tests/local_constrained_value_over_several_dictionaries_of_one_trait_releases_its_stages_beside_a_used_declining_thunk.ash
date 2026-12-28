// expect: used! p7p72t7 6q7q7t7 hh8t7 10iit7 pp2t7 4rrt7 1y 3yt7 5yt7 200001yt7 1000
// A constrained local value taking two dictionaries of one trait (`x + x` and `y + y` over two type
// variables), with and without a third, applied at concrete types and by a generic local function:
// the arena twin of its stage could not tell the dictionaries apart, so the counted stage had no
// arena copy and every application left it, its environment and its captures live. Nested and flat
// pairs of results; in a loop of 0, 1, 2 and 100,000 iterations; read after 1,000 further
// allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let makeNested (tag: Str) =
    (let both x y =
        if x == x
        then (x + x, (y + y, tag))
        else (x, (y, "never"))
    in both)

let makeFlat (tag: Str) =
    (let both x y = (x + x, y + y, tag)
    in both)

let run (u: Int) =
    (let l = makeNested("t" + num(u))
    in
        let k = makeFlat("t" + num(u))
        in
            let f n m =
                match l(n)(m) with
                    | (v, (w, t)) -> (w, v, t)
            in
                let g n m =
                    match k(n)(m) with
                        | (v, w, t) -> (w, v, t)
                in (f(1)("p" + num(u)), f("q" + num(u))(3), l("h")(4), l(5)("i"), g(1)("p"), g("r")(2)))

let loops (u: Int) (n: Int) =
    (let k = makeNested("t" + num(u))
    in
        let recursive walk (i: Int) (total: Int) (last: Str) =
            if i == 0
            then num(total) + last
            else
                match k(1)("y") with
                    | (v, (_w, t)) -> walk(i - 1)(total + v)("y" + t)
        in walk(n)(1)("y"))

let all = run(7)

let looped = loops(7)(0) + " " + loops(7)(1) + " " + loops(7)(2) + " " + loops(7)(100000)

let noise = churn(1000)([])

match all with
    | ((a, b, c), (d, e, f), (g, (h, i)), (j, (k, l)), (m, n, o), (p, q, r)) ->
        Ashes.IO.print(usedThunk(0) + " " + a + num(b) + c + " " + num(d) + e + f + " " + g + num(h) + i + " " + num(j) + k + l + " " + m + num(n) + o + " " + num(p) + q + r + " " + looped + " " + num(Ashes.Collection.List.length(noise)))

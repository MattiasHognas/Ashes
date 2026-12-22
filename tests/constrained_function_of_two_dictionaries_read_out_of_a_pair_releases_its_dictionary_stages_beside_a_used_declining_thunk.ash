// expect: used! 2006qqab7aa5.0ab7bbab7zz 135 5666670
// A constrained local function needing a dictionary per constrained variable (`pairUp2 x y =
// (x + x, y + y, tag)`) is read out of a pair: its element is applied to one dictionary after
// another, each application but the last a fresh closure stage. The stages are asked for whole
// as the element is, and released once the element itself is handed over. Two and three
// dictionaries, the element applied twice, an empty and a non-empty list behind the tag; 0, 1, 2
// and 100,000 calls, and a result built after 1,000 further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (xs: List(Str)) (m: Int) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp2 x y = (x + x, y + y, tag)
        in
            let pairUp3 x y z = (x + x, y + y, z + z, tag)
            in
                let p = (pairUp2, 1)
                in
                    let q = (pairUp3, pairUp2)
                    in
                        let s = noise(m)([])
                        in
                            match (p, q) with
                                | ((f, n), (g, h)) ->
                                    match (f(n + s)("q"), g(n)("a")(2.5), h("b")(n), f(1)("z")) with
                                        | ((v, w, t), (a, b, c, u), (d, e, r), (_i, j, _k)) -> Ashes.Text.fromInt(v + a + e) + w + t + b + Ashes.Text.fromFloat(c) + u + d + r + j)

let recursive loop (i: Int) (n: Int) (acc: Int) =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + Ashes.Text.byteLength(run(["ab" + Ashes.Text.fromInt(i), "cd"])(0)) + Ashes.Text.byteLength(run([])(1)))

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])(1000)

let small = loop(0)(0)(0) + loop(0)(1)(0) + loop(0)(2)(0)

let big = loop(0)(100000)(0)

Ashes.IO.print(usedThunk(0) + " " + first + " " + Ashes.Text.fromInt(small) + " " + Ashes.Text.fromInt(big))

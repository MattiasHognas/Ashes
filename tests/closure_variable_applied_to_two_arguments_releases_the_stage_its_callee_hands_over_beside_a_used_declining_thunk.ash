// expect: used! 2002qab7 qqab710.01000 48 1988890
// A closure read out of a pair and applied to two arguments (`match p with (f, n) -> f(n)("q")`)
// is a callee the call cannot name: the stage its first application returns is asked for whole,
// and one handed over is kept by the caller and released at its exit, where it was left behind
// with its environment. Here the callee is a constrained local function's element, whose stage
// is a fresh closure over the dictionaries and a captured string; one and two dictionaries, 0,
// 1, 2 and 100,000 calls, and a result built after 1,000 further allocations. Beside a used declining thunk.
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
        let pairUp2 x y = (x + x, y, tag)
        in
            let p = (pairUp2, 1)
            in
                let s = noise(m)([])
                in
                    match p with
                        | (f, n) ->
                            match f(n + s)("q") with
                                | (v, w, t) -> Ashes.Text.fromInt(v) + w + t)

let both (xs: List(Str)) (m: Int) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp2 x y = (x + x, y + y, tag)
        in
            let p = (pairUp2, 2.5)
            in
                let s = noise(m)([])
                in
                    match p with
                        | (f, n) ->
                            match f("q")(n + n) with
                                | (v, w, t) -> v + t + Ashes.Text.fromFloat(w) + Ashes.Text.fromInt(s))

let recursive loop (i: Int) (n: Int) (acc: Int) =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + Ashes.Text.byteLength(run(["ab" + Ashes.Text.fromInt(i), "cd"])(0)) + Ashes.Text.byteLength(both([])(0)))

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])(1000)

let second = both(["ab" + Ashes.Text.fromInt(7), "cd"])(1000)

let small = loop(0)(0)(0) + loop(0)(1)(0) + loop(0)(2)(0)

let big = loop(0)(100000)(0)

Ashes.IO.print(usedThunk(0) + " " + first + " " + second + " " + Ashes.Text.fromInt(small) + " " + Ashes.Text.fromInt(big))

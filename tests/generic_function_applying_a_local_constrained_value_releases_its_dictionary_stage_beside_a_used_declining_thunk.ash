// expect: used! 7 b7 aat7 7t7 q1q1t7 8t7 a3 107 9 1y 9yxx 17yxxxx 800001yxx st7 1000
// A constrained local value (`l = make(..)`) applied by a generic local function: the result holds a
// value of the function's own type variable, so nothing copied it before the dictionary stage was
// released, and every application left the stage, its environment and its captures live. The stage
// is replaced by its arena copy. The generic function's result is a value of the variable, a pair,
// a list and the value itself; one stage and two; escaping with and without a wrapper; in a loop
// of 0, 1, 2 and 100,000 iterations, and with the pair's string threaded; read after 1,000
// further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let makeTwo (tag: Str) =
    (let pairUp x y = (x + y, tag)
    in pairUp)

let makeList (tag: Str) =
    (let listUp x = [(x + x, tag), (x, tag)]
    in listUp)

let makeSame (tag: Str) =
    (let keepIt x =
        if x == x
        then (x, tag)
        else (x, "never")
    in keepIt)

let results (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let two = makeTwo("t" + Ashes.Text.fromInt(u))
        in
            let many = makeList("t" + Ashes.Text.fromInt(u))
            in
                let same = makeSame("t" + Ashes.Text.fromInt(u))
                in
                    let sum n =
                        given (acc) ->
                            match l(n) with
                                | (v, t) -> acc + v
                    in
                        let pair n =
                            given (acc) ->
                                match two(acc)(n) with
                                    | (v, t) -> (v, t)
                        in
                            let list n = many(n)
                            in
                                let value n =
                                    match same(n) with
                                        | (v, t) -> v
                                in (sum(1)(5), sum("")("b" + Ashes.Text.fromInt(u)), pair("a")("a"), pair(3)(4), list("q" + Ashes.Text.fromInt(1)), list(4), value("a" + Ashes.Text.fromInt(3))))

let pick (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) -> acc + v
        in
            if u > 1
            then f(u)
            else
                given (acc) -> f(1)(acc) + 100)

let loops (u: Int) (n: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let recursive walk (m: Int) y total =
            if m == 0
            then total
            else
                match l(y) with
                    | (v, t) -> walk(m - 1)(y)(total + v)
        in
            (walk(n)(4)(1), walk(if n > 2
            then 1
            else n)("x")("y")))

let threaded (u: Int) (n: Int) =
    (let l = makeSame("t" + Ashes.Text.fromInt(u))
    in
        let recursive walk (m: Int) y total =
            if m == 0
            then (y, total)
            else
                match l(y) with
                    | (v, t) -> walk(m - 1)(v)(t)
        in walk(n)("s")("z"))

let all = results(7)

let one = pick(1)

let other = pick(2)

let showLoops pair =
    match pair with
        | (n, s) -> Ashes.Text.fromInt(n) + s

let none =
    0
    |> loops(7)
    |> showLoops

let once =
    1
    |> loops(7)
    |> showLoops

let twice =
    2
    |> loops(7)
    |> showLoops

let big =
    100000
    |> loops(7)
    |> showLoops

let last = threaded(7)(100000)

let noise = churn(1000)([])

match (all, last) with
    | ((a, b, (c, d), (e, f), (g, h) :: _, (i, _j) :: (_k, m) :: _, p), (q, r)) ->
        Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(a) + " " + b + " " + c + d + " " + Ashes.Text.fromInt(e) + f + " " + g + h + " " + Ashes.Text.fromInt(i) + m + " " + p + " " + Ashes.Text.fromInt(one(5)) + " " + Ashes.Text.fromInt(other(5)) + " " + none + " " + once + " " + twice + " " + big + " " + q + r + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
    | _ -> Ashes.IO.print("wrong")

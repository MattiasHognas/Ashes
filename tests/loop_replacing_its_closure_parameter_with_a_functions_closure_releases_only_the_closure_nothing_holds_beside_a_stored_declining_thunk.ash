// expect: 5031 519 5132 4109 685 5033 used!
// Each iteration of a loop replaces its closure parameter by the closure a function returns. The
// earlier closure is released when nothing holds it, and kept while the new closure captures it,
// while another parameter, a pair or a list holds it, or when it is handed on unchanged.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let pick (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) == 3
                        then acc + v
                        else acc
        in
            if u > 1
            then f(u)
            else
                given (acc) -> f(1)(acc) + 100)

let noise (n: Int) =
    []
    |> churn(n)
    |> Ashes.Collection.List.length

let over (h: Int -> Int) (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) + h(1) % 7 > 2
                        then acc + v
                        else acc
        in
            if u % 3 == 0
            then f(u)
            else
                if u % 3 == 1
                then
                    given (acc) -> h(acc) % 1000 + 1
                else h)

let recursive hold (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        let s = h(1) + noise(20)
        in
            hold(i - 1)(pick(i))((acc + s) % 100000)

let recursive wrap (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        let s = h(1) + noise(20)
        in
            wrap(i - 1)(over(h)(i))((acc + s) % 100000)

let recursive shift (i: Int) (h: Int -> Int) (g: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1) + g(1)
    else
        let s = g(1) + noise(20)
        in
            shift(i - 1)(pick(i))(h)((acc + s) % 100000)

let recursive gather (i: Int) (h: Int -> Int) (hs: List(Int -> Int)) =
    if i <= 0
    then h :: hs
    else
        if noise(i % 5) == 2
        then
            gather(i - 1)(pick(i))(hs)
        else
            gather(i - 1)(pick(i))(h :: hs)

let recursive pairs (i: Int) (h: Int -> Int) (last: (Int -> Int, Int)) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        match last with
            | (g, k) ->
                let s = g(k) + noise(20)
                in
                    pairs(i - 1)(over(h)(i))((h, i))((acc + s) % 100000)

let recursive stay (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        let s = h(1) + noise(20)
        in
            stay(i - 1)(if i % 3 == 0
            then pick(i)
            else h)((acc + s) % 100000)

let recursive total (hs: List(Int -> Int)) (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + h(1))

let start =
    given (x: Int) -> x + 100

let show (n: Int) = Ashes.Text.fromInt(n) + " "

Ashes.IO.print(show(hold(60)(start)(0)) + show(wrap(12)(start)(0)) + show(shift(60)(start)(start)(0)) + show(1000
|> noise
|> total(gather(60)(start)([]))) + show(pairs(12)(start)((start, 1))(0)) + show(stay(60)(start)(0)) + usedThunk(0))

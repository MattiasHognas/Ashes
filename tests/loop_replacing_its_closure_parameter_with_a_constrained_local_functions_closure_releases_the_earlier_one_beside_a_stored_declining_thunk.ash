// expect: 101/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,1/100,19/100,17/100,15/100,13/100,11/100,9/100,7/100,5/100,3 2559 5032 3009 1000 used!
// A loop's closure parameter is replaced each iteration by a closure of a constrained local function.
// The earlier closure is released once nothing holds it: not when the new closure captures it, when
// it moves on to another parameter, or when a list keeps it and calls it after 1,000 allocations.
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

let noise (n: Int) =
    []
    |> churn(n)
    |> Ashes.Collection.List.length

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let recursive hold (i: Int) (h: Int -> Int) (acc: Str) =
    if i <= 0
    then
        acc + Ashes.Text.fromInt(h(1))
    else
        let l = make("t" + Ashes.Text.fromInt(i * 10))
        in
            let f n =
                given (a) ->
                    match l(n) with
                        | (v, t) ->
                            if Ashes.Text.byteLength(t) == 3
                            then a + v
                            else a
            in
                let s =
                    Ashes.Text.fromInt(h(1)) + "/" + Ashes.Text.fromInt([]
                    |> churn(100)
                    |> Ashes.Collection.List.length)
                in
                    hold(i - 1)(f(i))(acc + s + ",")

let recursive capture (i: Int) (h: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1)
    else
        let l = make("t" + Ashes.Text.fromInt(i))
        in
            let f n =
                given (a) ->
                    match l(n) with
                        | (v, t) ->
                            if Ashes.Text.byteLength(t) + h(1) % 7 > 2
                            then a + v
                            else a
            in
                let s = h(1) + noise(20)
                in
                    capture(i - 1)(f(i))((acc + s) % 100000)

let recursive shift (i: Int) (h: Int -> Int) (g: Int -> Int) (acc: Int) =
    if i <= 0
    then acc + h(1) + g(1)
    else
        let l = make("t" + Ashes.Text.fromInt(i))
        in
            let f n =
                given (a) ->
                    match l(n) with
                        | (v, t) ->
                            if Ashes.Text.byteLength(t) > 2
                            then a + v
                            else a
            in
                let s = g(1) + noise(20)
                in
                    shift(i - 1)(f(i))(h)((acc + s) % 100000)

let recursive gather (i: Int) (h: Int -> Int) (hs: List(Int -> Int)) =
    if i <= 0
    then h :: hs
    else
        let l = make("t" + Ashes.Text.fromInt(i))
        in
            let f n =
                given (a) ->
                    match l(n) with
                        | (v, t) ->
                            if Ashes.Text.byteLength(t) > 2
                            then a + v
                            else a
            in
                if noise(i % 5) == 2
                then
                    gather(i - 1)(f(i))(hs)
                else
                    gather(i - 1)(f(i))(h :: hs)

let recursive total (hs: List(Int -> Int)) (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + h(1))

let start =
    given (x: Int) -> x + 100

let show (n: Int) = Ashes.Text.fromInt(n) + " "

let hs = gather(60)(start)([])

let count = noise(1000)

Ashes.IO.print(hold(40)(start)("") + " " + show(capture(40)(start)(0)) + show(shift(60)(start)(start)(0)) + show(total(hs)(0)) + show(count) + usedThunk(0))

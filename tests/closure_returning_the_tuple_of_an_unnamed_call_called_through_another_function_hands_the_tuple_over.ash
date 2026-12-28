// expect: 392
// `run` applies a closure it is given and returns the result as it is. Handed a lambda that itself
// returns such a call's tuple (`run(given (n) -> run(make))`), nobody told the outer caller that the
// tuple was its own: it took a copy and left the first one, with the closure and the list the closure
// captures. Covered: two and three calls deep, the tuple bound by a let, one arm of a branch beside a
// known call's, a literal and another such call's, a captured tuple, a named function, the result
// read twice.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let counter (n: Int) =
    (let names = churn(n)([])
    in
        given (x: Int) -> x + sumLen(names))

let make (n: Int) = (counter(n), Ashes.Text.fromInt(n) + "ab")

let run f = f(3)

let same q = q

let two q = (q, q)

let use p =
    match p with
        | (f, s) -> f(1) + Ashes.Text.byteLength(s)

let recursive useAll ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> useAll(rest)(acc + use(p))

let q (n: Int) = run(make)

let workA1 (i: Int) =
    (given (n: Int) ->
        run(given (m: Int) -> run(make)))
    |> run
    |> use

let workA2 (i: Int) =
    (given (n: Int) ->
        let p = run(make)
        in p)
    |> run
    |> use

let workA3 (i: Int) =
    (given (n: Int) ->
        if i % 2 == 0
        then run(make)
        else make(n))
    |> run
    |> use

let workA4 (i: Int) =
    (given (n: Int) -> run(make))
    |> run
    |> same
    |> use

let workA6 (i: Int) =
    use(run(q)) + use(q(1))

let workA8 (i: Int) =
    match (given (n: Int) -> run(make))
    |> run
    |> two with
        | (a, b) -> use(a) + use(b)

let workB1 (i: Int) =
    (let r = run(make)
    in
        use(run(given (n: Int) -> r)) + use(r))

let workB2 (i: Int) =
    (let r = run(make)
    in
        use(run(given (n: Int) ->
            if i % 2 == 0
            then r
            else run(make))) + use(r))

let workB3 (i: Int) =
    (given (n: Int) ->
        if i % 3 == 0
        then run(make)
        else
            if i % 3 == 1
            then
                (given (x: Int) -> x + n, "lit")
            else make(n))
    |> run
    |> use

let workB4 (i: Int) =
    (given (n: Int) ->
        match i % 3 with
            | 0 -> run(make)
            | 1 ->
                let p = run(make)
                in p
            | _ ->
                run(given (k: Int) -> make(k)))
    |> run
    |> use

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + workA1(i) + workA2(i) + workA3(i) + workA4(i) + workA6(i) + workA8(i) + workB1(i) + workB2(i) + workB3(i) + workB4(i))

0
|> rounds(4)
|> Ashes.Text.fromInt
|> Ashes.IO.print

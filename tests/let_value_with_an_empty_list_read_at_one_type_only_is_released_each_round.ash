// expect: 6t6:t6#1t1:t6,t5,t4,t3,t2,t1,t0,t1,t2#6t6y:t6#6t6:t6#3t3:#2t2+0+2t2:!#4000 7998 1000
// A round binds a tuple whose list is empty, and one use of the name says of what type it is: a
// local loop with a written parameter type, a match consing a text, or a constructor's field. The
// tuple is counted and released with the round. A tuple read at two types stays open, and so does
// one read twice at one type beside it.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i), tx(i + 1)])

let show (v: (Int, Str, List(Str))) =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive burn n acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else burn(n - 1)(tx(n) :: acc)

let recursive total xs sum =
    match xs with
        | [] -> sum
        | x :: r -> total(r)(sum + x)

let recursive through start i n (st: (Int, Str, List(Str))) =
    if i == n
    then st
    else
        let q =
            match mk(i - i % 2 - i % 3) with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j (a: (Int, Str, List(Str))) =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                match inner(start)(st) with
                    | (k, s, js) -> through(start)(i + 1)(n)((k, s, tx(i) :: js))

let recursive matched i n (st: (Int, Str, List(Str))) =
    if i == n
    then st
    else
        let q = (i, tx(i) + "y", [])
        in
            match q with
                | (k, s, js) -> matched(i + 1)(n)((k, s, tx(i) :: js))

let recursive built i n (st: (Int, Str, List(Str))) =
    if i == n
    then st
    else
        let q = (i, tx(i), [])
        in
            let recursive inner j (a: (Int, Str, List(Str))) =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                match inner(0)(st) with
                    | (k, s, js) -> built(i + 1)(n)((k, s, tx(i) :: js))

let plain n =
    (let q = (n, tx(n), [])
    in
        let f =
            given (u: Unit) -> show(q)
        in f(Unit))

let both n =
    (let q = (n, tx(n), [])
    in
        let sum =
            match q with
                | (_, _, ns) -> total(ns)(0)
        in
            match q with
                | (k, s, _) -> Ashes.Text.fromInt(k) + s + "+" + Ashes.Text.fromInt(sum) + "+" + show(q) + "!")

let recursive sizes i n sum =
    if i == n
    then sum
    else
        let q = ("w", i, [])
        in
            match q with
                | (s, k, ks) -> sizes(i + 1)(n)(sum + total(k % 2 :: ks)(0) + Ashes.Text.byteLength(s) * (k % 2 + 1) - k % 2)

let size n =
    match 1
    |> mk
    |> built(0)(n) with
        | (k, s, js) ->
            k + total(Ashes.Collection.List.map(given (t) -> Ashes.Text.byteLength(t) / 2)(js))(0)

let last =
    1
    |> mk
    |> through(0)(0)(7)

let first =
    1
    |> mk
    |> through(1)(0)(7)

Ashes.IO.print(show(last) + "#" + show(first) + "#" + show(1
|> mk
|> matched(0)(7)) + "#" + show(1
|> mk
|> built(0)(7)) + "#" + plain(3) + "#" + both(2) + "#" + Ashes.Text.fromInt(sizes(0)(4000)(-2000)) + " " + Ashes.Text.fromInt(size(4000) * 1 + 3997) + " " + Ashes.Text.fromInt(burn(1000)([])))

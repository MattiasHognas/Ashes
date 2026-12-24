// expect: t903,t904/t904 t900,t901/t901 t901 | a,b,t0,t1/t1 n,t0,t1/t1+t900,t901/t901 t0,t1/t1 | a,b,t0,t1/t1 n,t0,t1/t1+t900,t901/t901 t901+t0,t1/t1 | t2 t1+n,t0,t1/t1+t900,t901/t901 t0,t1/t1+t0,t1/t1 | a,b,t6,t7/t7 t2+n,t3,t4/t4+t1+n,t0,t1/t1+t900,t901/t901 t0,t1/t1+t0,t1/t1+t0,t1/t1+t0,t1/t1 | t10 48 58 | a,b,t24,t25/t25 100 116
// Two functions calling each other in tail position hand on a state bound by a let: a cell over the
// texts and the closure matched out of a call's result, with a text consed onto the texts, or the
// result as it is. The state, or the new cell, is consed onto an accumulator the same functions
// carry, in every round or by the round's number. 0, 1, 2, 3, 7, 12 and 25 rounds.
type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let mk i =
    match i % 3 with
        | 0 ->
            Ls([tx(i), tx(i + 1)])(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

let recursive ping i n st acc =
    if i >= n
    then st :: acc
    else
        let a =
            match mk(i / 2) with
                | Ls(js, g) -> Ls("n" :: js)(g)
                | o -> o
        in
            if i % 8 == 6
            then pong(i + 1)(n)(st)(a :: acc)
            else pong(i + 1)(n)(a)(st :: acc)
and pong i n st acc =
    if i >= n
    then st :: acc
    else ping(i + 1)(n)(st)(acc)

let recursive tick (i: Int) (n: Int) st acc =
    if i >= n
    then st :: acc
    else
        let a =
            match mk(0) with
                | Ls(js, g) -> Ls(js)(g)
                | o -> o
        in tock(i + 1)(n)(st)(a :: acc)
and tock (i: Int) (n: Int) st acc =
    if i >= n
    then acc
    else tick(i + 1)(n)(st)(acc)

let recursive step (i: Int) (n: Int) st =
    if i >= n
    then st
    else
        let a =
            match mk(i) with
                | Ls(js, g) -> Ls("a" :: "b" :: js)(g)
                | o -> o
        in back(i + 1)(n)(a)
and back (i: Int) (n: Int) st =
    if i >= n
    then st
    else step(i + 1)(n)(st)

let all vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("+")

let recursive sum (s: Str) (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else sum(s)(i - 1)(acc + Ashes.Text.byteLength(s))

let line n =
    (let first =
        ping(0)(n)(mk(900))([])
    in
        let second =
            tick(0)(n)(mk(901))([])
        in
            show(903
            |> mk
            |> step(0)(n)) + " " + (if n < 8
            then all(first) + " " + all(second)
            else
                Ashes.Text.fromInt(sum(all(first))(1)(0)) + " " + Ashes.Text.fromInt(sum(all(second))(1)(0))))

[0, 1, 2, 3, 7, 12, 25]
|> Ashes.Collection.List.map(line)
|> Ashes.Text.join(" | ")
|> Ashes.IO.print

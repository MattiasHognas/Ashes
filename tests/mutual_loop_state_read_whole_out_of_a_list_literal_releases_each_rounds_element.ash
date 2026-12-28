// expect: 900 q | t0 t0 | t0+t0 t0+t0 | t2+t0 m:t2,k+t0 | t2+t2+t0 m:t2,k+m:t2,k+t0 | t6+t4+t2+t0 t12+t4:t5+m:t2,k+m:t2,k+t0 | 79 | 155
// Two functions calling each other in tail position hand on a state taken whole, or by its text, out
// of a list literal of fresh elements: under a guard, through the name of the whole element, or the
// first, second or third element by the round's number. The state is consed onto an accumulator by
// the other function. 0, 1, 2, 3, 4, 7, 12 and 25 rounds.
type R =
    | Name(Str)
    | Other(Int)
    | Many(Str, List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Name(s) -> s
        | Other(k) -> Ashes.Text.fromInt(k)
        | Many(s, ss) -> s + ":" + Ashes.Text.join(",")(ss)

let recursive ping i n st acc =
    if i == n
    then st :: acc
    else
        match [i
        |> tx
        |> Name, Other(i)] with
            | x :: _ ->
                let a =
                    match x with
                        | Name(s) when i % 4 == 0 -> Name(s)
                        | other -> other
                in pong(i + 1)(n)(a)(acc)
            | _ -> pong(i + 1)(n)(st)(acc)
and pong i n st acc =
    if i == n
    then st :: acc
    else ping(i + 1)(n)(st)(st :: acc)

let recursive second (i: Int) (n: Int) st acc =
    if i >= n
    then st :: acc
    else
        match [Many(tx(i))([tx(i + 1)]), i * 2
        |> tx
        |> Name, Many("m")([tx(i), "k"])] with
            | x :: y :: z :: _ ->
                if i % 3 == 0
                then again(i + 1)(n)(y)(acc)
                else
                    if i % 3 == 1
                    then again(i + 1)(n)(x)(st :: acc)
                    else again(i + 1)(n)(z)(acc)
            | _ -> again(i + 1)(n)(st)(acc)
and again (i: Int) (n: Int) st acc =
    if i >= n
    then st :: acc
    else second(i + 1)(n)(st)(st :: acc)

let all vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("+")

let line n =
    (let text =
        all(ping(0)(n)(Other(900))([])) + " " + all(second(0)(n)(Name("q"))([]))
    in
        if n < 8
        then text
        else
            text
            |> Ashes.Text.byteLength
            |> Ashes.Text.fromInt)

[0, 1, 2, 3, 4, 7, 12, 25]
|> Ashes.Collection.List.map(line)
|> Ashes.Text.join(" | ")
|> Ashes.IO.print

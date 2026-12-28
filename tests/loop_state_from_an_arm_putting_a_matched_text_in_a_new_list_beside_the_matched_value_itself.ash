// expect: t0 t1,t2 z # p,t4,t4 t4,t4,t4,t4,t4,t4 two:t2,t2,p,t2,t2,t2,t2 # 10227
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Zero

type Box =
    | Box(R, Str)
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    match i % 4 with
        | 0 ->
            i
            |> tx
            |> Name
        | 1 -> Jobs([tx(i), tx(i + 1)])
        | 2 ->
            Two(tx(i))([tx(i + 1)])
        | _ -> Zero

let show v =
    match v with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let bx i =
    if i % 5 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive walk i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                walk(i + 1)(n)(match x with
                    | Name(s) -> Jobs([s])
                    | o -> o)
            | Hollow -> walk(i + 1)(n)(st)

let recursive longer i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                longer(i + 1)(n)(match x with
                    | Name(s) -> Jobs(["p", s, s])
                    | Two(s, js) -> Two("two")([s])
                    | o -> o)
            | Hollow -> longer(i + 1)(n)(st)

let recursive longest i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                longest(i + 1)(n)(match x with
                    | Name(s) -> Jobs([s, s, s, s, s, s])
                    | Two(s, js) -> Two("two")([s, s, "p", s, s, s, s])
                    | o -> o)
            | Hollow -> longest(i + 1)(n)(st)

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(show(i
        |> mk
        |> longest(0)(i % 11)) + show(i
        |> mk
        |> walk(0)(i % 11)) + show(i
        |> mk
        |> longer(0)(i % 11))))

Ashes.IO.print(show(walk(0)(1)(Zero)) + " " + show(walk(0)(2)(Zero)) + " " + show(walk(7)(8)(Zero)) + " # " + show(longer(4)(5)(Zero)) + " " + show(longest(4)(5)(Zero)) + " " + show(longest(2)(3)(Zero)) + " # " + Ashes.Text.fromInt(rounds(500)(0)))

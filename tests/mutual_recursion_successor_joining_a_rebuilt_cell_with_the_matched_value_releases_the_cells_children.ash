// expect: 329 362 377 t8t15:t8,t9 t0 t0
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Three(Str, Str, List(Str))
    | Zero

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let mk i =
    match i % 5 with
        | 0 ->
            i
            |> tx
            |> Name
        | 1 ->
            i
            |> ls
            |> Jobs
        | 2 ->
            i
            |> ls
            |> Two(tx(i))
        | 3 ->
            i
            |> ls
            |> Three(tx(i))(tx(i + 7))
        | _ -> Zero

let show v =
    match v with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Three(a, b, js) -> a + b + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

type Box =
    | Box(R, Str)
    | Hollow

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive pingA i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                pongA(i + 1)(n)(match x with
                    | Two(s, _) ->
                        match st with
                            | Jobs(js) -> Two(s)(js)
                            | Two(_, js) -> Two(s)(js)
                            | _ -> Name(s)
                    | Name(s) -> Three(s)(s)([])
                    | o -> o)
            | Hollow -> pongA(i + 1)(n)(st)
and pongA i n st =
    if i == n
    then st
    else pingA(i + 1)(n)(st)

let recursive pingB i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                pongB(i + 1)(n)(match x with
                    | Name(s) -> Name(s)
                    | o -> o)
            | Hollow -> pongB(i + 1)(n)(st)
and pongB i n st =
    if i == n
    then st
    else pingB(i + 1)(n)(st)

let recursive pingC i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                pongC(i + 1)(n)(match x with
                    | Name(s) -> Jobs([s])
                    | o -> o)
            | Hollow -> pongC(i + 1)(n)(st)
and pongC i n st =
    if i == n
    then st
    else pingC(i + 1)(n)(st)

let recursive rounds walk i acc =
    if i == 60
    then acc
    else
        rounds(walk)(i + 1)(acc + Ashes.Text.byteLength(i % 23
        |> walk
        |> show))

let a =
    rounds(given (n) ->
        900
        |> mk
        |> pingA(0)(n))(0)(0)

let b =
    rounds(given (n) ->
        901
        |> mk
        |> pingB(0)(n))(0)(0)

let c =
    rounds(given (n) ->
        902
        |> mk
        |> pingC(0)(n))(0)(0)

Ashes.IO.print(Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b) + " " + Ashes.Text.fromInt(c) + " " + show(903
|> mk
|> pingA(0)(9)) + " " + show(pingB(0)(2)(Zero)) + " " + show(pingC(0)(2)(Zero)))

// expect: t0,t1/t901 t1,t2/t901 t2,t3/t901 t2,t3/t901|t0,t1/t1 t0,t1/t1 t0,t1/t1 t3,t4/t4|900,900/t901 t0,t1/t1|t900
type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let mk i =
    Ls([tx(i), tx(i + 1)])(given (k: Int) -> tx(k + i))

let recursive ping i n st =
    if i >= n
    then st
    else
        let a =
            match mk(i / 2) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | o -> o
                | o -> o
        in pong(i + 1)(n)(a)
and pong i n st =
    if i >= n
    then st
    else ping(i + 1)(n)(st)

let recursive pingKeeping i n st =
    if i >= n
    then st
    else
        let a =
            match mk(i / 2) with
                | Ls(js, g) ->
                    match st with
                        | Plain(_) -> Ls(js)(g)
                        | Ls(k :: _, _) when i == 6 -> Ls(js)(g)
                        | o -> o
                | o -> o
        in pongKeeping(i + 1)(n)(a)
and pongKeeping i n st =
    if i >= n
    then st
    else pingKeeping(i + 1)(n)(st)

let first =
    Ls(["900", "900"])(given (k: Int) -> tx(k + 900))

let shown = Ashes.Text.join(" ")

Ashes.IO.print(shown([900
|> mk
|> ping(0)(1)
|> show, 900
|> mk
|> ping(0)(3)
|> show, 900
|> mk
|> ping(0)(5)
|> show, first
|> ping(0)(6)
|> show]) + "|" + shown([Plain("p")
|> pingKeeping(0)(1)
|> show, Plain(tx(1))
|> pingKeeping(0)(2)
|> show, Plain(tx(1))
|> pingKeeping(0)(5)
|> show, Plain(tx(1))
|> pingKeeping(0)(9)
|> show]) + "|" + shown([first
|> pingKeeping(0)(5)
|> show, Plain("q")
|> pingKeeping(0)(5)
|> ping(0)(1)
|> show]) + "|" + show(900
|> tx
|> Plain
|> ping(0)(5)))

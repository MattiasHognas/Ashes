// expect: St998:t998,t999 N St998:t998,t999 St6:t6,t7
// A member of a mutually recursive group hands on a let that is either the old state or a cell rebuilt around a part matched out of a fresh value, chosen by an if or by a match arm: the reference the rebuilt cell took to the part is released when the back edge copies the cell, over 1,000 and 7 rounds
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 4 == 0
    then None
    else Some((tx(i), [tx(i), tx(i + 1)]))

let show v =
    match v with
        | Some((s, js)) -> "S" + s + ":" + Ashes.Text.join(",")(js)
        | None -> "N"

type Box =
    | Box(Maybe((Str, List(Str))), Str)
    | Hollow

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive ping i n st =
    if i == n
    then st
    else
        let r =
            if i % 3 == 0
            then st
            else
                match bx(i) with
                    | Box(x, _) ->
                        match x with
                            | Some(p) -> Some(p)
                            | None -> None
                    | Hollow -> st
        in pong(i + 1)(n)(r)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let recursive tick i n st =
    if i == n
    then st
    else
        let r =
            match bx(i) with
                | Box(x, _) ->
                    match x with
                        | Some(p) -> Some(p)
                        | None -> None
                | Hollow -> st
        in tock(i + 1)(n)(r)
and tock i n st =
    if i == n
    then st
    else tick(i + 1)(n)(st)

Ashes.IO.print(show(900
|> mk
|> ping(0)(1000)) + " " + show(900
|> mk
|> ping(0)(7)) + " " + show(900
|> mk
|> tick(0)(1000)) + " " + show(900
|> mk
|> tick(0)(7)))

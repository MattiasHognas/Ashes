// expect: t0a t1b t40 # t1a t2b t1b # t2a t2b t2b # t43 t4b t43 # 2200
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let named i (st: Unit -> Str) =
    (let a =
        match op(i) with
            | Some(x) ->
                given (u: Unit) -> x(Unit) + "a"
            | None -> st
    in a)

let twice i (st: Unit -> Str) =
    (let st2 = st
    in
        let a =
            if i % 3 == 0
            then st2
            else
                let b =
                    match op(i) with
                        | Some(x) ->
                            given (u: Unit) -> x(Unit) + "b"
                        | None -> st
                in b
        in
            let c = a
            in c)

let shown i =
    (let st =
        i + 40
        |> mk
        |> twice(i)
    in named(i)(st)(Unit) + " " + twice(i + 1)(st)(Unit) + " " + st(Unit))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i % 7)))

Ashes.IO.print(shown(0) + " # " + shown(1) + " # " + shown(2) + " # " + shown(3) + " # " + Ashes.Text.fromInt(rounds(0)(0)))

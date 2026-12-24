// expect: = #t900 t800#t900,t0,t900 t800,t0,t800#t0,t1,t900,t0,t900 t0,t800,t800,t0,t800#t6,t7,t4e,t6,t4,t5,t2e,t4,t2,t3,t0e,t2,t0,t1,t900,t0,t900 t6,t800,t800,t6,t4,t800,t800,t4,t2,t800,t800,t2,t0,t800,t800,t0,t800
type Hold =
    | Fn(Str, List(Str))
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let text t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> "err"

let texts t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> ["err"]

let made i = [tx(i), tx(i + 1)]

let recursive chosen i n st acc =
    if i == n
    then acc
    else
        match st with
            | Fn(s, h :: _) ->
                let t =
                    async(if i % 2 == 0
                    then s + "e"
                    else h)
                in
                    chosen(i + 1)(n)(Fn(text(t))([tx(i), h]))(s :: h :: acc)
            | Fn(s, []) -> chosen(i + 1)(n)(Plain(s))(s :: acc)
            | Plain(p) ->
                chosen(i + 1)(n)(Fn(p)([tx(i), p]))(p :: acc)

let recursive listed i n st acc =
    if i == n
    then acc
    else
        match st with
            | Fn(s, h :: _) ->
                let big = made(i)
                in
                    let t =
                        async(if i % 2 == 0
                        then big
                        else [s, h])
                    in
                        listed(i + 1)(n)(t
                        |> texts
                        |> Fn(h))(s :: h :: acc)
            | Fn(s, []) -> listed(i + 1)(n)(Plain(s))(s :: acc)
            | Plain(p) ->
                listed(i + 1)(n)(Fn(p)([tx(i), p]))(p :: acc)

let walk n =
    Ashes.Text.join(",")(chosen(0)(n)(900
    |> tx
    |> Plain)([])) + " " + Ashes.Text.join(",")(listed(0)(n)(800
    |> tx
    |> Plain)([]))

["=" + walk(0), walk(1), walk(2), walk(3), walk(9)]
|> Ashes.Text.join("#")
|> Ashes.IO.print

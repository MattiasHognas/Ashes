// expect: 0 1 1 2 2 | 0 1 1 3 334 | 0 1 2 2 167
let recursive grow s n =
    if n == 0
    then s
    else grow(s + s)(n - 1)

let pad = grow("0123456789")(10)

let tx i = "t" + Ashes.Text.fromInt(i) + pad

let ls i = [tx(i), tx(i + 1)]

let recursive long xs acc =
    match xs with
        | [] -> acc
        | h :: t ->
            long(t)(if Ashes.Text.byteLength(h) > 10000
            then acc + 1
            else acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let read xs =
    match burn(1000)([]) with
        | [] -> 0
        | _ -> long(xs)(0)

let finish i st =
    if i == 1
    then []
    else "end" :: st

let recursive leaving i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match ls(i) with
                | h :: _ ->
                    let a = h :: st
                    in
                        if i % 4 == 0
                        then leaving(i + 1)(n)(a)
                        else
                            if i % 4 == 3
                            then finish(i)(a)
                            else leaving(i + 1)(n)(st)
                | [] -> st)

let recursive ping i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match ls(i) with
                | h :: _ ->
                    let a = h :: st
                    in
                        if i % 3 == 0
                        then pong(i + 1)(n)(a)
                        else
                            if i % 3 == 1
                            then ping(i + 1)(n)(a)
                            else ping(i + 1)(n)(st)
                | [] -> st)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let recursive high i n st =
    if i == n
    then st
    else
        match ls(i) with
            | h :: _ ->
                let a = h :: st
                in
                    match i % 11 with
                        | 0 -> high(i + 1)(n)(a)
                        | 1 -> low(i + 1)(n)(a)
                        | 3 -> low(i + 1)(n)(st)
                        | 7 when i > 900 -> finish(i)(a)
                        | _ -> high(i + 1)(n)(st)
            | [] -> st
and low i n st =
    if i == n
    then st
    else high(i + 1)(n)(st)

let counts walk =
    [0, 1, 2, 7, 1000]
    |> Ashes.Collection.List.map(given (n) ->
        []
        |> walk(0)(n)
        |> read
        |> Ashes.Text.fromInt)
    |> Ashes.Text.join(" ")

Ashes.IO.print(counts(leaving) + " | " + counts(ping) + " | " + counts(high))

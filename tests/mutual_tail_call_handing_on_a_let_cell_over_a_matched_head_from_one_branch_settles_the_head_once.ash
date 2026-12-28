// expect: t36,t30,t18,t12,t6,t0,t900,t901|t36,t30,t18,t12,t6,t0,t900,t901;t36,t30,t18,t12,t6,t0,t900,t901;t30,t18,t12,t6,t0,t900,t901;t30,t18,t12,t6,t0,t900,t901;t30,t18,t12,t6,t0,t900,t901;t30,t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t18,t12,t6,t0,t900,t901;t12,t6,t0,t900,t901;t12,t6,t0,t900,t901;t12,t6,t0,t900,t901;t12,t6,t0,t900,t901;t6,t0,t900,t901;t6,t0,t900,t901;t6,t0,t900,t901;t6,t0,t900,t901;t0,t900,t901;t0,t900,t901;t0,t900,t901;t0,t900,t901;t900,t901|10243893

let recursive grow s n =
    if n == 0
    then s
    else grow(s + s)(n - 1)

let pad = grow("0123456789")(10)

let tx i = "t" + Ashes.Text.fromInt(i) + pad

let short s =
    pad
    |> Ashes.Text.split(s)
    |> Ashes.Text.join("")

let mk i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let recursive churn k acc =
    if k == 0
    then acc
    else
        churn(k - 1)(acc + Ashes.Text.byteLength(tx(k)))

let recursive ping i n st acc =
    if i >= n
    then (st, acc)
    else
        match (mk(i), tx(i)) with
            | (x, _) ->
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    if i % 3 == 0
                    then pong(i + 1)(n)(a)(st :: acc)
                    else pong(i + 1)(n)(st)(acc)
and pong i n st acc =
    if i >= n
    then (st, acc)
    else ping(i + 1)(n)(st)(st :: acc)

let joined xs =
    xs
    |> Ashes.Text.join(",")
    |> short

match ping(0)(40)(mk(900))([]) with
    | (st, acc) ->
        let c = churn(1000)(0)
        in
            Ashes.IO.print(joined(st) + "|" + Ashes.Text.join(";")(Ashes.Collection.List.map(joined)(acc)) + "|" + Ashes.Text.fromInt(c))

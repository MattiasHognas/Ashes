// expect: t12,t10,t8,t6,t2,t0,t900,t901|t21,t20,t18,t17,t17,t16,t14,t13,t12,t11,t11,t10,t9,t8,t8,t7,t6,t5,t3,t2,t2,t1,t900,t901|10243893
// A loop whose state stays in the arena matches a text out of a counted list and conses it onto
// the state in a let, handing the cell on from one branch only: the cell holds a reference of its
// own to the text, so the matched value is released each round. 13 and 21 rounds, 10 KB texts,
// read after 1,000 further allocations.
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

let recursive named i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    match x with
                        | h :: _ ->
                            let a = h
                            in
                                let b = a :: st
                                in
                                    if i % 2 == 0
                                    then named(i + 1)(n)(b)
                                    else named(i + 1)(n)(st)
                        | [] -> named(i + 1)(n)(st))

let recursive direct i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    match x with
                        | h :: k :: _ ->
                            let b = k :: h :: st
                            in
                                if i % 3 != 0
                                then direct(i + 1)(n)(b)
                                else direct(i + 1)(n)(st)
                        | _ -> direct(i + 1)(n)(st))

let joined xs =
    xs
    |> Ashes.Text.join(",")
    |> short

let r1 =
    900
    |> mk
    |> named(0)(13)

let r2 =
    900
    |> mk
    |> direct(0)(21)

let c = churn(1000)(0)

Ashes.IO.print(joined(r1) + "|" + joined(r2) + "|" + Ashes.Text.fromInt(c))

// expect: t12,t6,t3,t0,t900,t901|t13,t12,t6,t3,t0,t900,t901|b,t12,b,b,t6,b,t3,b,t0,t900,t901|t13,t12,c,t11,t10,c,t8,t7,t7,t6,c,t4,t3,c,t2,t1,t1,t0,t900,t901

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let recursive seldom i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        if i % 3 == 0
                        then seldom(i + 1)(n)(a)
                        else seldom(i + 1)(n)(st))

let recursive leaving i n st0 =
    (let st = st0
    in
        match (mk(i), tx(i)) with
            | (x, _) ->
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    if i >= n
                    then a
                    else
                        if i % 3 == 0
                        then leaving(i + 1)(n)(a)
                        else leaving(i + 1)(n)(st))

let recursive keptLater i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        let b = "b" :: a
                        in
                            if i % 3 == 0
                            then keptLater(i + 1)(n)(b)
                            else keptLater(i + 1)(n)(st))

let recursive twoHeads i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            match (mk(i), tx(i)) with
                | (x, _) ->
                    let a =
                        match x with
                            | h :: k :: _ -> k :: h :: st
                            | h :: _ -> h :: st
                            | [] -> st
                    in
                        match i % 3 with
                            | 0 -> twoHeads(i + 1)(n)(a)
                            | 1 -> twoHeads(i + 1)(n)("c" :: a)
                            | _ -> twoHeads(i + 1)(n)(st))

let joined xs = Ashes.Text.join(",")(xs)

Ashes.IO.print(joined(900
|> mk
|> seldom(0)(13)) + "|" + joined(900
|> mk
|> leaving(0)(13)) + "|" + joined(900
|> mk
|> keptLater(0)(13)) + "|" + joined(900
|> mk
|> twoHeads(0)(13)))

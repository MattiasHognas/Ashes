// expect: t2,t0,t900,t901|t2,t0,t900,t901|t3,t2,t1,t0,t900,t901;t6,t5,t3,t2,t1,t0,t900,t901|t3,t0,t900,t901;t18,t15,t12,t6,t3,t0,t900,t901|t3,t0,t900,t901|40002
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let recursive inArgument i n st0 =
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
                        inArgument(i + 1)(n)(if i % 2 == 0
                        then a
                        else st))

let recursive inBranches i n st0 =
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
                        if i % 2 == 0
                        then inBranches(i + 1)(n)(a)
                        else inBranches(i + 1)(n)(st))

let recursive orAnswered i n st0 =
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
                        if i % 7 == 6
                        then a
                        else orAnswered(i + 1)(n)(a))

let recursive inArms i n st0 =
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
                        match i % 3 with
                            | 0 -> inArms(i + 1)(n)(a)
                            | 1 -> inArms(i + 2)(n)(st)
                            | _ -> inArms(i + 1)(n)([tx(i)]))

let recursive plainList i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            let x = mk(i)
            in
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    if i % 3 == 0
                    then plainList(i + 1)(n)(a)
                    else plainList(i + 1)(n)(st))

let joined xs = Ashes.Text.join(",")(xs)

Ashes.IO.print(joined(900
|> mk
|> inArgument(0)(6)) + "|" + joined(900
|> mk
|> inBranches(0)(6)) + "|" + joined(900
|> mk
|> orAnswered(0)(5)) + ";" + joined(900
|> mk
|> orAnswered(0)(20)) + "|" + joined(900
|> mk
|> inArms(0)(6)) + ";" + joined(900
|> mk
|> inArms(0)(21)) + "|" + joined(900
|> mk
|> plainList(0)(6)) + "|" + Ashes.Text.fromInt(900
|> mk
|> inArgument(0)(100000)
|> Ashes.Collection.List.length))

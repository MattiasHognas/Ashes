// expect: t900,t0,t1001,t1999|t900,t901,t902,t999|t900,t0,t1,t998|t900,t0,t1,t998|t900,t0,t0,t998 1000
// A let that only renames the closure parameter of a loop, written in a self loop or made for the member of a mutually recursive group that returns its parameter: the state is chosen by an if or by a match on a fresh value, over 0, 1, 2 and 1,000 rounds, and the results are read after 1,000 further allocations
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

type Box =
    | Box(Unit -> Str, Str)
    | Hollow

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive pairChoose i n st =
    if i == n
    then st
    else
        pairOther(i + 1)(n)(if i % 3 == 0
        then mk(i)
        else st)
and pairOther i n st =
    if i == n
    then st
    else
        pairChoose(i + 1)(n)(if i % 5 == 0
        then st
        else mk(i + 1000))

let recursive ringChoose i n st =
    if i == n
    then st
    else
        ringLeft(i + 1)(n)(if i % 2 == 0
        then st
        else mk(i))
and ringLeft i n st =
    if i == n
    then st
    else ringRight(i + 1)(n)(st)
and ringRight i n st =
    if i == n
    then st
    else
        ringChoose(i + 1)(n)(if i % 7 == 0
        then mk(i + 2000)
        else st)

let recursive pairMatch i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, _) -> x
                | Hollow -> st
        in pairMatched(i + 1)(n)(a)
and pairMatched i n st =
    if i == n
    then st
    else
        let a =
            match bx(i) with
                | Box(x, _) -> x
                | Hollow -> st
        in pairMatch(i + 1)(n)(a)

let recursive selfMatch i n st0 =
    (let st = st0
    in
        if i == n
        then st
        else
            let a =
                match bx(i) with
                    | Box(x, _) -> x
                    | Hollow -> st
            in selfMatch(i + 1)(n)(a))

let recursive selfTwice i n st0 =
    (let st = st0
    in
        let again = st
        in
            if i == n
            then again
            else
                selfTwice(i + 1)(n)(if i % 2 == 0
                then mk(i)
                else again))

let kept =
    [[900
    |> mk
    |> pairChoose(0)(0), 901
    |> mk
    |> pairChoose(0)(1), 902
    |> mk
    |> pairChoose(0)(2), 903
    |> mk
    |> pairChoose(0)(1000)], [900
    |> mk
    |> ringChoose(0)(0), 901
    |> mk
    |> ringChoose(0)(1), 902
    |> mk
    |> ringChoose(0)(2), 903
    |> mk
    |> ringChoose(0)(1000)], [900
    |> mk
    |> pairMatch(0)(0), 901
    |> mk
    |> pairMatch(0)(1), 902
    |> mk
    |> pairMatch(0)(2), 903
    |> mk
    |> pairMatch(0)(1000)], [900
    |> mk
    |> selfMatch(0)(0), 901
    |> mk
    |> selfMatch(0)(1), 902
    |> mk
    |> selfMatch(0)(2), 903
    |> mk
    |> selfMatch(0)(1000)], [900
    |> mk
    |> selfTwice(0)(0), 901
    |> mk
    |> selfTwice(0)(1), 902
    |> mk
    |> selfTwice(0)(2), 903
    |> mk
    |> selfTwice(0)(1000)]]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let line ws =
    ws
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(",")

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(line)(kept)) + " " + Ashes.Text.fromInt(noise))

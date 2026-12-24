// expect: t900,t0,t0,t18 t900,t0,t0,t19 t1!,t2!,t3! t0 t900,t0,t0,t18|t900,t0,t0,t18
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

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
    else pairChoose(i + 1)(n)(st)

let recursive ringA i n st =
    if i == n
    then st
    else
        ringB(i + 1)(n)(if i % 3 == 0
        then mk(i)
        else st)
and ringB i n st =
    if i == n
    then st
    else
        ringC(i + 1)(n)(if i % 5 == 4
        then mk(i)
        else st)
and ringC i n st =
    if i == n
    then st
    else ringA(i + 1)(n)(st)

let louder i n st =
    given (u) ->
        show(pairChoose(i)(n)(st)) + "!"

let through i n st = pairChoose(i)(n)(st)

let walks f =
    [900
    |> mk
    |> f(0)(0), 901
    |> mk
    |> f(0)(1), 902
    |> mk
    |> f(0)(2), 903
    |> mk
    |> f(0)(20)]

let one f =
    901
    |> mk
    |> f(0)(1)

let shown vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(",")

let applied f =
    Ashes.Collection.List.map(given (i) ->
        i
        |> mk
        |> f(i)(i))([1, 2, 3])

Ashes.IO.print(shown(walks(pairChoose)) + " " + shown(walks(ringA)) + " " + shown(applied(louder)) + " " + show(one(pairChoose)) + " " + shown(walks(through)) + "|" + shown(walks(pairChoose)))

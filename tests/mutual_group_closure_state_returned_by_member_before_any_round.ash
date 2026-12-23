// expect: t900,t901,t902,t903|t900,t0,t0,t998|t900,t901,t902,t903|t900,t0,t0,t999 1000
// A closure is the state of mutually tail-recursive functions, passed through or rebuilt by a call: a member returns its parameter before any round and after 1, 2 and 1,000 rounds, in a pair and in a ring of three, and the results are read after 1,000 further allocations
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

let recursive pairThrough i n st =
    if i == n
    then st
    else pairBack(i + 1)(n)(st)
and pairBack i n st =
    if i == n
    then st
    else pairThrough(i + 1)(n)(st)

let recursive pairBuild i n st =
    if i == n
    then st
    else
        i
        |> mk
        |> pairKeep(i + 1)(n)
and pairKeep i n st =
    if i == n
    then st
    else pairBuild(i + 1)(n)(st)

let recursive ringThrough i n st =
    if i == n
    then st
    else ringNext(i + 1)(n)(st)
and ringNext i n st =
    if i == n
    then st
    else ringLast(i + 1)(n)(st)
and ringLast i n st =
    if i == n
    then st
    else ringThrough(i + 1)(n)(st)

let recursive ringBuild i n st =
    if i == n
    then st
    else
        i
        |> mk
        |> ringSecond(i + 1)(n)
and ringSecond i n st =
    if i == n
    then st
    else ringThird(i + 1)(n)(st)
and ringThird i n st =
    if i == n
    then st
    else ringBuild(i + 1)(n)(st)

let walkBuild n =
    900
    |> mk
    |> ringBuild(0)(n)

let kept =
    [[900
    |> mk
    |> pairThrough(0)(0), 901
    |> mk
    |> pairThrough(0)(1), 902
    |> mk
    |> pairThrough(0)(2), 903
    |> mk
    |> pairThrough(0)(1000)], [900
    |> mk
    |> pairBuild(0)(0), 901
    |> mk
    |> pairBuild(0)(1), 902
    |> mk
    |> pairBuild(0)(2), 903
    |> mk
    |> pairBuild(0)(1000)], [900
    |> mk
    |> ringThrough(0)(0), 901
    |> mk
    |> ringThrough(0)(1), 902
    |> mk
    |> ringThrough(0)(2), 903
    |> mk
    |> ringThrough(0)(1000)], [walkBuild(0), walkBuild(1), walkBuild(2), walkBuild(1000)]]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let line ws =
    ws
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(",")

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(line)(kept)) + " " + Ashes.Text.fromInt(noise))

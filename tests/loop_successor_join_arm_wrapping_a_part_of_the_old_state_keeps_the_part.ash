// expect: t900/t900/t900/t900/t900|/t900/t901,t902/t900:4/Fn/t900/100000/1000
// A loop's next state is a join written at the self call, and an arm builds a new cell around a
// part matched out of the old state. The back edge copied the cell and released the references
// its construction should have taken; it had taken none for the matched part, so releasing the
// old state freed the part under the new one. Covered: a text and a list part, a type with
// closure fields, an `if` around the match, 0, 1, 2 and 100,000 rounds, read after other work.
type Hold =
    | Fn(Str, Str)
    | Plain(Str)

type Wide =
    | Call(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Text(Str)

type Jobs =
    | Many(List(Str), Int)
    | Few(List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let show v =
    match v with
        | Fn(s, f) -> "Fn"
        | Plain(s) -> s

let showWide v =
    match v with
        | Call(s, f) -> s + "/" + f(Unit)
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Text(s) -> s

let showJobs v =
    match v with
        | Many(js, k) -> Ashes.Text.join(",")(js) + ":" + Ashes.Text.fromInt(k)
        | Few(js) -> Ashes.Text.join(",")(js)

let recursive loop i n st =
    if i == n
    then st
    else
        loop(i + 1)(n)(match st with
            | Fn(s, f) -> Plain(s)
            | Plain(s) -> Plain(s))

let recursive wide i n st =
    if i == n
    then st
    else
        wide(i + 1)(n)(match st with
            | Call(s, f) -> Text(s)
            | Ls(js, g) -> Ls([])(g)
            | Text(s) ->
                Ls([s])(given (k: Int) -> s))

let recursive jobs i n st =
    if i == n
    then st
    else
        jobs(i + 1)(n)(if i % 2 == 0
        then
            match st with
                | Many(js, k) -> Few(js)
                | Few(js) -> Few(js)
        else
            match st with
                | Many(js, k) -> Many(js)(k + 1)
                | Few(js) -> Many(js)(i + 1))

let start =
    903
    |> tx
    |> Fn(tx(900))

let none =
    start
    |> loop(0)(0)
    |> show

let one =
    903
    |> tx
    |> Fn(tx(900))
    |> loop(0)(1)
    |> show

let two =
    903
    |> tx
    |> Fn(tx(900))
    |> loop(0)(2)
    |> show

let five =
    903
    |> tx
    |> Fn(tx(900))
    |> loop(0)(5)
    |> show

let wideOne =
    (given (u: Unit) -> tx(903))
    |> Call(tx(900))
    |> wide(0)(1)
    |> showWide

let wideFive =
    (given (u: Unit) -> tx(903))
    |> Call(tx(900))
    |> wide(0)(5)
    |> showWide

let jobsOne =
    7
    |> Many([tx(901), tx(902)])
    |> jobs(0)(1)
    |> showJobs

let jobsFour =
    Few([tx(900)])
    |> jobs(0)(4)
    |> showJobs

let many =
    match 903
    |> tx
    |> Fn(tx(900))
    |> loop(0)(100000) with
        | Plain(s) -> s
        | Fn(s, f) -> f

let made = noise(1000)([])

Ashes.IO.print(two + "/" + one + "/" + five + "/" + many + "/" + wideOne + "|" + wideFive + "/" + jobsOne + "/" + jobsFour + "/" + none + "/" + show(loop(0)(3)(start)) + "/" + Ashes.Text.fromInt(noise(100000)([])) + "/" + Ashes.Text.fromInt(made))

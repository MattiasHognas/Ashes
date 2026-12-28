// expect: used!t1/t4:c2,t1,t2|p/t0:t1|p/t3:t4|p/c8:t7,t8#t1/t4:c2,t1,t2|t0/t0:t1|t3/t3:t4|t3/t3:t4#t1/t4:c2,t1,t2|b/t0:t1|b/t3:t4|b/c8:t7,t8#t1/t4:c2,t1,t2|s/t0:|s/t3:|s/t7:t8
// The next state is a record holding the rest of a list the round matched, beside a declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k + n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(i)(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = ls(i))

let show (v: Run) = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive rest i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                rest(i + 1)(n)(Run(name = "p", go = given (u: Unit) -> s, jobs = js))
            | [] -> rest(i + 1)(n)(st)

let recursive whole i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js -> whole(i + 1)(n)(Run(name = s, go = cl(s), jobs = js))
            | [] -> st

let recursive bound i n st =
    if i == n
    then st
    else
        let w = ls(i)
        in
            match w with
                | s :: js -> bound(i + 1)(n)(Run(name = "b", go = cl(s), jobs = js))
                | [] ->
                    i
                    |> mk
                    |> bound(i + 1)(n)

let recursive second i n st =
    if i == n
    then st
    else
        match ls(i) with
            | _ :: _ :: js ->
                second(i + 1)(n)(Run(name = "s", go = i
                |> tx
                |> cl, jobs = js))
            | _ -> second(i + 1)(n)(st)

let row run =
    Ashes.Text.join("|")([1
    |> mk
    |> run(0)(0)
    |> show, 2
    |> mk
    |> run(0)(1)
    |> show, 3
    |> mk
    |> run(0)(4)
    |> show, 5
    |> mk
    |> run(0)(8)
    |> show])

Ashes.IO.print(usedThunk(Unit) + row(rest) + "#" + row(whole) + "#" + row(bound) + "#" + row(second))

// expect: used! t0/t3:t0,t1|t0/t3:t0,t1|t1/t4:t1,t2 t0/t3:t0,t1|t2/t5:t2,t3|t2/t5:t2,t3 3 t43/t46:t43,t44|t43/t46:t43,t44|t4/t7:t4,t5 t43/t46:t43,t44|t5/t8:t5,t6|t5/t8:t5,t6 3 15632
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

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = [tx(i), tx(i + 1)])

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let show v = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive answers fs =
    match fs with
        | [] -> []
        | f :: rest -> f(1) :: answers(rest)

let recursive answersLast fs =
    match fs with
        | [] -> []
        | f :: rest ->
            let others = answersLast(rest)
            in f(2) :: others

let through fs = answers(fs)

let step i (st: Run) =
    match op(i) with
        | Some(x) ->
            if i % 3 == 1
            then st
            else x
        | None -> st

let walk n =
    (let st =
        n + 40
        |> mk
        |> step(n)
    in
        let fs =
            [given (_x) -> st, given (x) -> step(n + x)(st), given (x) -> mk(n + x)]
        in
            Ashes.Text.join("|")(fs
            |> answers
            |> Ashes.Collection.List.map(show)) + " " + Ashes.Text.join("|")(fs
            |> answersLast
            |> Ashes.Collection.List.map(show)) + " " + Ashes.Text.fromInt(fs
            |> through
            |> Ashes.Collection.List.length))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(usedThunk(Unit) + " " + walk(0) + " " + walk(3) + " " + Ashes.Text.fromInt(rounds(0)(0)))

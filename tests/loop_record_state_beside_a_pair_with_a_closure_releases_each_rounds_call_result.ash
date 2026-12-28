// expect: used!|w:t4,t51/q:1/w:t3,t41|t901:t4,t5901/t901:1/t901:t2,t3901|v:t4,t54|2210
type Rec =
    | name: Str
    | jobs: List(Str)
    | num: Int

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = Rec(name = tx(i), jobs = [tx(i), tx(i + 1)], num = i)

let show v = v.name + ":" + Ashes.Text.join(",")(v.jobs) + Ashes.Text.fromInt(v.num)

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let last i n (st: Rec) k =
    match k with
        | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)

// Every state is a new record over a list of the round's call result.
let recursive renewed i n (st: Rec) k =
    if i == n
    then last(i)(n)(st)(k)
    else
        match mk(i) with
            | x ->
                let a = Rec(name = "w", jobs = x.jobs, num = 1)
                in
                    renewed(i + 1)(n)(a)((Rec(name = "q", jobs = [], num = 1), given (j: Int) -> show(st)))

// The state merges the one before with a part of the call's result, or stays.
let recursive merged i n (st: Rec) k =
    if i == n
    then last(i)(n)(st)(k)
    else
        match op(i) with
            | Some(x) ->
                let a = st with jobs = x.jobs
                in
                    merged(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)((Rec(name = st.name, jobs = [], num = 1), given (j: Int) -> show(st)))
            | None ->
                merged(i + 1)(n)(st)((Rec(name = st.name, jobs = [], num = 1), given (j: Int) -> show(st)))

// The state itself is answered.
let recursive answered i n (st: Rec) k =
    if i == n
    then st
    else
        match op(i) with
            | Some(x) ->
                answered(i + 1)(n)(if i % 3 == 0
                then st
                else Rec(name = "v", jobs = x.jobs, num = i))((st, given (j: Int) -> show(st)))
            | None -> answered(i + 1)(n)(st)(k)

let first =
    (mk(902), given (j: Int) -> "k0")

let walk n =
    renewed(0)(n)(mk(900))(first) + "|" + merged(0)(n)(mk(901))(first) + "|" + show(answered(0)(n)(mk(903))(first))

let recursive rounds i acc =
    if i == 30
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(usedThunk(Unit) + "|" + walk(5) + "|" + Ashes.Text.fromInt(rounds(0)(0)))

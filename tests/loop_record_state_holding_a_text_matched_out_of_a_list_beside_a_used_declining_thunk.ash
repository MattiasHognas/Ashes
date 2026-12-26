// expect: used!t1/t4:c2,t1,t2|t0/t5:|t3/t6:|c8/t8:#t1/t4:c2,t1,t2|t0/t5:c3,c4,t2,t3|t3/t6:t3,t4|t3/t8:c6,c7,t5,t6#t1/t4:c2,t1,t2|t0/t5:|t3/t6:|t7/t8:#t1/t4:c2,t1,t2|t0/t0:|t3/t3:|c8/c8:#t1/t4:c2,t1,t2|t0/t5:|t3/t6:|c8/t8:#7gl/r|2gc4/c3|8gc10/c9
// The next state is a record holding a text matched out of a list of the round, beside a declining thunk.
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

type Two =
    | first: Int
    | act: Unit -> Str
    | left: Str
    | right: Str

let showTwo (v: Two) = Ashes.Text.fromInt(v.first) + v.act(Unit) + v.left + "/" + v.right

let recursive headed i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ -> headed(i + 1)(n)(Run(name = s, go = st.go, jobs = []))
            | [] -> headed(i + 1)(n)(st)

let recursive jobbed i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ -> jobbed(i + 1)(n)(Run(name = s, go = st.go, jobs = st.jobs))
            | [] -> st

let recursive letted i n st =
    if i == n
    then st
    else
        let s = tx(i)
        in letted(i + 1)(n)(Run(name = s, go = st.go, jobs = []))

let recursive fresh i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ -> fresh(i + 1)(n)(Run(name = s, go = cl(s), jobs = []))
            | [] -> fresh(i + 1)(n)(st)

let recursive both i n (st: Two) =
    if i == n
    then st
    else
        match ls(i) with
            | s :: r :: _ -> both(i + 1)(n)(Two(first = i, act = st.act, left = r, right = s))
            | _ -> both(i + 1)(n)(st)

let recursive shared i n st =
    if i == n
    then st
    else
        match match ls(i) with
            | s :: _ -> [s, s]
            | [] -> [] with
            | s :: _ -> shared(i + 1)(n)(Run(name = s, go = st.go, jobs = []))
            | [] -> shared(i + 1)(n)(st)

let two = Two(first = 7, act = cl("g"), left = "l", right = "r")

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

Ashes.IO.print(usedThunk(Unit) + row(headed) + "#" + row(jobbed) + "#" + row(letted) + "#" + row(fresh) + "#" + row(shared) + "#" + showTwo(both(0)(0)(two)) + "|" + showTwo(both(0)(3)(two)) + "|" + showTwo(both(0)(9)(two)))

// expect: used!t1/t4:c2,t1,t2|t0/t5:|t2/t6:|t6/t8:#t1/t4:c2,t1,t2|t0/t5:t0,t1|t2/t6:c3,c4,t2,t3|t6/t8:t6,t7#t1/t4:c2,t1,t2|t0/t5:t0,t1|t2/t6:c3,c4,t2,t3|t6/t8:t6,t7
// A record over the state answered by a function of the round, beside a declining thunk.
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

let recursive two i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(i % 2)
                |> two(i + 1)(n)

let recursive listed i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = ls(i))
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(i % 2)
                |> listed(i + 1)(n)

let recursive plain i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = ls(i))
        in
            plain(i + 1)(n)(if i % 2 == 0
            then q
            else st)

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
    |> run(0)(7)
    |> show])

Ashes.IO.print(usedThunk(Unit) + row(two) + "#" + row(listed) + "#" + row(plain))

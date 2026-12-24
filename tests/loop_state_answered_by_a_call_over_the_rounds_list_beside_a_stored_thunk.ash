// expect: used!nt1/ft1:c1x1,t1,t2,t3|p/c2x1:c2x2,t2,t3,t4|p/t3:t4,t5#nt1/ft1:c1x1,t1,t2,t3|c2x1/ft2:c2x1,c2x2,t2,t3,t4|c10x1/ft3:c10x1,t10,t11,t12#nt1/ft1:c1x1,t1,t2,t3|c/c2x1t2:c2x2,t2,t3,t4|c/c10x1t10:t10,t11,t12#nt1/ft1:c1x1,t1,t2,t3|t2/c2x1:c2x2,t2,t3,t4|t10/c10x1:t10,t11,t12#nt1/ft1:c1x1,t1,t2,t3|nt2rrr/ft2:c2x2,t2,t3,t4|nt3rrrr/ft3:t4,t5#nt1/ft1:c1x1,t1,t2,t3|f/c2x1:t2,t3,t4|e/c8x1:c10x1,t10,t11,t12#500
// The state is a record with a closure, kept in the arena since the stored thunk is generic. A call
// answers the next state, which may point into the list the round took apart.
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
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k) + "x" + Ashes.Text.fromInt(n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(i)(i % 3)([tx(i), tx(i + 1), tx(i + 2)])

let fn s =
    given (u: Unit) -> s

let mk i = Run(name = "n" + tx(i), go = fn("f" + tx(i)), jobs = ls(i))

let show (v: Run) = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let recursive inner j m (a: Run) =
    if j >= m
    then a
    else inner(j + 1)(m)(a)

let answer c (a: Run) (b: Run) =
    if c
    then a
    else b

let recursive tail i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                Run(name = "p", go = given (u: Unit) -> s, jobs = js)
                |> inner(0)(i % 3)
                |> tail(i + 1)(n)
            | [] -> st

let recursive whole i n st =
    if i == n
    then st
    else
        let w = ls(i)
        in
            match w with
                | s :: _ ->
                    Run(name = s, go = st.go, jobs = w)
                    |> inner(0)(i % 3)
                    |> whole(i + 1)(n)
                | [] -> whole(i + 1)(n)(st)

let recursive chosen i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                st
                |> answer(i % 2 == 0)(Run(name = "c", go = given (u: Unit) -> s + tx(i), jobs = js))
                |> chosen(i + 1)(n)
            | [] -> chosen(i + 1)(n)(st)

let recursive named i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                let r =
                    inner(1)(i % 4)(Run(name = tx(i), go = given (u: Unit) -> s, jobs = js))
                in named(i + 1)(n)(r)
            | [] ->
                st
                |> inner(0)(2)
                |> named(i + 1)(n)

let recursive read i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                Run(name = st.name + "r", go = st.go, jobs = js)
                |> inner(0)(1)
                |> read(i + 1)(n)
            | [] -> inner(0)(i)(st)

let recursive first i n st =
    if i == n
    then st
    else
        match (ls(i), st.jobs) with
            | (s :: _, _ :: js) ->
                Run(name = "f", go = given (u: Unit) -> s, jobs = js)
                |> answer(i % 3 == 1)(st)
                |> first(i + 1)(n)
            | (js, _) ->
                Run(name = "e", go = st.go, jobs = js)
                |> inner(0)(1)
                |> first(i + 1)(n)

let row run =
    show(1
    |> mk
    |> run(0)(0)) + "|" + show(2
    |> mk
    |> run(0)(3)) + "|" + show(3
    |> mk
    |> run(0)(11))

let rows = [row(tail), row(whole), row(chosen), row(named), row(read), row(first)] |> Ashes.Text.join("#")

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(Unit) + rows + "#" + Ashes.Text.fromInt(noise))

// expect: used!nt1/ft1:c1x1,t1,t2,t3|p/ft2:c2x2,t2,t3,t4|p/ft3:t4,t5#nt1/ft1:c1x1,t1,t2,t3|p/p:c2x2,t2,t3,t4|p/b:t10,t11,t12#nt1/ft1:c1x1,t1,t2,t3|a/c2x1:c2x2,t2,t3,t4|a/c10x1:t10,t11,t12#p/c1x1:t1,t2,t3#p/c2x1:c2x2,t2,t3,t4#nt4/ft4:#500
// A record with a closure is built over the fields of another one, which a call then answers. The
// reference the argument took to the list goes to the caller of the loop with the other owners.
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

let recursive rebuilt j m (a: Run) =
    if j >= m
    then a
    else
        rebuilt(j + 1)(m)(let s = a.name
        in
            Run(name = "p", go = given (u: Unit) -> s, jobs = a.jobs))

let recursive over i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                (let x =
                    Run(name = "n", go = given (u: Unit) -> s, jobs = js)
                in Run(name = "p", go = st.go, jobs = x.jobs))
                |> inner(0)(i % 3)
                |> over(i + 1)(n)
            | [] -> st

let recursive both i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                (let x =
                    Run(name = s, go = given (u: Unit) -> s, jobs = js)
                in
                    let t = x.name
                    in
                        Run(name = "b", go = given (u: Unit) -> t, jobs = x.jobs))
                |> rebuilt(0)(i % 3)
                |> both(i + 1)(n)
            | [] ->
                st
                |> rebuilt(0)(i % 3)
                |> both(i + 1)(n)

let recursive arms i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                (let x =
                    Run(name = tx(i), go = given (u: Unit) -> s, jobs = js)
                in
                    if i % 2 == 0
                    then Run(name = "a", go = x.go, jobs = x.jobs)
                    else Run(name = x.name, go = st.go, jobs = st.jobs))
                |> inner(0)(1)
                |> arms(i + 1)(n)
            | [] -> arms(i + 1)(n)(st)

let once i =
    match ls(i) with
        | s :: js ->
            inner(0)(i % 3)(let x =
                Run(name = "o", go = given (u: Unit) -> s, jobs = js)
            in Run(name = "p", go = x.go, jobs = x.jobs))
        | [] -> mk(i)

let row run =
    show(1
    |> mk
    |> run(0)(0)) + "|" + show(2
    |> mk
    |> run(0)(3)) + "|" + show(3
    |> mk
    |> run(0)(11))

let rows =
    [row(over), row(both), row(arms), 1
    |> once
    |> show, 2
    |> once
    |> show, 4
    |> once
    |> show] |> Ashes.Text.join("#")

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(Unit) + rows + "#" + Ashes.Text.fromInt(noise))

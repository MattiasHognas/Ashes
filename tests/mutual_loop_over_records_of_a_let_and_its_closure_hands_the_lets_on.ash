// expect: used!w/t4t4 t9/t9 1287
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx (i: Int) = "t" + Ashes.Text.fromInt(i)

let mk (i: Int) =
    (let s = tx(i)
    in
        Run(name = s, go = given (u: Unit) -> s, jobs = []))

let show (v: Run) = v.name + "/" + v.go(Unit) + Ashes.Text.join(",")(v.jobs)

let part (x: Run) = Run(name = "w", go = x.go, jobs = x.name :: x.jobs)

let recursive ping (i: Int) (n: Int) (st: Run) =
    if i == n
    then st
    else
        let a =
            let s = tx(i)
            in
                part(Run(name = s, go = given (u: Unit) -> s, jobs = []))
        in
            pong(i + 1)(n)(if i % 2 == 0
            then a
            else st)
and pong (i: Int) (n: Int) (st: Run) =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let recursive rounds (i: Int) (acc: Int) =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(900
        |> mk
        |> ping(0)(i % 7)
        |> show))

Ashes.IO.print(usedThunk(Unit) + show(9
|> mk
|> ping(0)(5)) + " " + show(9
|> mk
|> ping(0)(0)) + " " + Ashes.Text.fromInt(rounds(0)(0)))

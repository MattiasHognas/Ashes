// expect: t0.. t0.. t4.. t2,t1,t0,s
type Box =
    | Box(Unit -> Str, Str)
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let bx i =
    if i % 2 == 1
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive loop i n st =
    if i == n
    then
        let w =
            (given (u: Unit) -> st(Unit) + ".", i)
        in
            match w with
                | (a, b) -> a
    else
        match bx(i) with
            | Box(x, _) ->
                let a =
                    given (u: Unit) -> x(Unit) + "."
                in
                    let b = a
                    in loop(i + 1)(n)(b)
            | Hollow -> loop(i + 1)(n)(st)

let walk n =
    900
    |> mk
    |> loop(0)(n)

let step i (st: List(Str)) = async(tx(i) :: st)

// An operation that awaits one of its own, which leaves every function type out of counted data.
let recursive later i n (st: List(Str)) =
    async(if i == n
    then st
    else
        match await step(i)(st) with
            | Ok(nx) ->
                match await later(i + 1)(n)(nx) with
                    | Ok(r) -> r
                    | Error(_) -> st
            | Error(_) -> st)

let waited n =
    match ["s"]
    |> later(0)(n)
    |> Ashes.Task.run with
        | Ok(st) -> Ashes.Text.join(",")(st)
        | Error(_) -> "error"

Ashes.IO.print(show(walk(1)) + " " + show(walk(2)) + " " + show(walk(5)) + " " + waited(3))

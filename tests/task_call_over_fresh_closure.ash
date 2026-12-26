// expect: t0|t900|t900-t2|t5!t900|t3.t2.t1.t900|t7t7|1626
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let run t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r(Unit)
        | Error(_) -> "e"

let runs t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> "e"

let picked i (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in
        match mks(i) with
            | x :: _ -> x
            | [] -> st)

let named i (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in st(Unit) + "-" + tx(i))

let both (f: Unit -> Str) (g: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in f(Unit) + "!" + g(Unit))

let recursive walk i (st: Unit -> Str) =
    async(if i == 0
    then st(Unit)
    else
        match await walk(i - 1)(st) with
            | Ok(r) -> tx(i) + "." + r
            | Error(_) -> "x")

let bound i =
    (let st = mk(i)
    in
        run(picked(3)(st)) + st(Unit))

let recursive many i acc =
    if i == 0
    then acc
    else
        many(i - 1)(acc + Ashes.Text.byteLength(i
        |> mk
        |> picked(i)
        |> run) + Ashes.Text.byteLength(i
        |> mk
        |> named(i)
        |> runs))

Ashes.IO.print(run(900
|> mk
|> picked(0)) + "|" + run(900
|> mk
|> picked(3)) + "|" + runs(900
|> mk
|> named(2)) + "|" + runs(900
|> mk
|> both(mk(5))) + "|" + runs(900
|> mk
|> walk(3)) + "|" + bound(7) + "|" + Ashes.Text.fromInt(many(150)(0)))

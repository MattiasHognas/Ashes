// expect: t0|t0|t900|t3|t4|t900|t900|t5t5|t0t100|t6.|831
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

let made i =
    async(let _w = await Ashes.Task.sleep(0)
    in mk(i))

let bound i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        let q = mk(i)
        in q)

let madeOrGiven i (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in
        if i == 0
        then mk(i)
        else st)

let oneOfTwo i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        let q = mk(i)
        in
            let r = mk(i + 1)
            in
                if i == 3
                then q
                else r)

let given2 (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in st)

let twice i =
    (let st = mk(i)
    in
        run(given2(st)) + st(Unit))

let headOf i (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in
        match mks(i) with
            | x :: y :: _ ->
                let a = x(Unit)
                in
                    if a == "t0"
                    then
                        given (u: Unit) -> a + y(u)
                    else y
            | _ -> st)

let wrapped i =
    async(let q = mk(i)
    in
        let _w = await Ashes.Task.sleep(0)
        in
            given (u: Unit) -> q(u) + ".")

let recursive many i acc =
    if i == 0
    then acc
    else
        many(i - 1)(acc + Ashes.Text.byteLength(i
        |> made
        |> run) + Ashes.Text.byteLength(i
        |> oneOfTwo
        |> run) + Ashes.Text.byteLength(i
        |> mk
        |> madeOrGiven(i % 2)
        |> run))

Ashes.IO.print(run(made(0)) + "|" + run(900
|> mk
|> madeOrGiven(0)) + "|" + run(900
|> mk
|> madeOrGiven(1)) + "|" + run(oneOfTwo(3)) + "|" + run(bound(4)) + "|" + run(900
|> mk
|> headOf(3)) + "|" + run(900
|> mk
|> given2) + "|" + twice(5) + "|" + run(900
|> mk
|> headOf(0)) + "|" + run(wrapped(6)) + "|" + Ashes.Text.fromInt(many(100)(0)))
